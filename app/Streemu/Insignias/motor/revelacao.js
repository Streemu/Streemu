/* Página da revelação de insígnia nova (spec 042, seção 14). O app manda os dados com PostWebMessageAsJson depois do "iniciada":
     { tipo: "revelacao", itens: [{ id, nome, frase, raridade, cor?, base, manifest }], leve: bool, fundo: "#rrggbb" }
     { tipo: "fundo", fundo: "#rrggbb" }   o tema do app mudou com a janela aberta
   A página responde ao app com:
     { tipo: "iniciada" }                  a página carregou e espera os dados
     { tipo: "vista", ids: ["..."] }       insignias que a pessoa virou (uma por clique; todas as que sobram no "Virar todas")
     { tipo: "fechar" }                    X, botão Fechar ou Esc
     { tipo: "erro", texto }               falha que só vai ao log
   "leve" é a opção "Animações leves" do Streemu: sem antecipação, vira na hora, sem efeitos nem ambiente, só o som da revelação. Fora dela a animação toca sempre,
   inclusive com o jogo em tela cheia e com o Windows pedindo menos movimento (decisão de 2026-12-02). Fechar no meio guarda as insignias ainda não viradas: só o que foi
   avisado em "vista" o app marca como visto.
   Engasgo (spec 042, 15.5): com a insignia de costas a página já decodifica todas as imagens do manifesto (camadas, insígnia, foil, relevo, máscaras), pinta o "céu" do verso com
   opacidade mínima e monta a frente escondida atrás do verso (premontar); a virada só troca opacidade e ordem de empilhamento. Esse miolo (verso, antecipação, virada, pré-montagem)
   mora em revelacao-insignia.js, que o fichário também usa (spec 043, passo 4); aqui ficam a fila, o "Virar todas" e os botões da janela. */
(function () {
  "use strict";
  /* Hospedada na casca web (spec 054, fatia 3): a mesma página abre num iframe do fichário (`revelacao.html?casca=1&esquema=dark|light`) e fala com a casca por postMessage no lugar da ponte da
     WebView2. Nada muda na janela do WinForms: sem `casca=1` (ou sem pai) o código segue o caminho de sempre. As mensagens a mais, só da casca:
       página -> casca  { tipo: "voar", id, x, y, w, h }  a insígnia virada vai sair (Próxima, Fechar, Esc): a casca a leva ao bolso e responde "seguir"
       casca -> página  { tipo: "seguir" } | { tipo: "fechar" } | { tipo: "som", ligado }   e, no "revelacao", `som` (a casca decide se pode tocar: modo leve, live, botão de som) */
  const hospedada = window.parent !== window && /[?&]casca=1(&|$)/.test(location.search);
  const ponte = hospedada ? null : window.chrome && window.chrome.webview;
  const enviar = hospedada
    ? (msg) => { try { window.parent.postMessage(msg, "*"); /* a casca pode ter origem opaca (NavigateToString); só vai id/retângulo e quem ouve confere o quadro */ } catch (_) { /* a casca já tirou a página */ } }
    : (msg) => { try { if (ponte) ponte.postMessage(msg); } catch (_) { /* o app já fechou a janela */ } };
  let somLigado = true;
  if (hospedada) {
    document.documentElement.classList.add("hospedada");
    const esquema = (/[?&]esquema=(dark|light)(&|$)/.exec(location.search) || [])[1];
    if (esquema) document.documentElement.style.colorScheme = esquema; // o mesmo esquema da casca: senão o navegador pinta o fundo do iframe opaco
    somLigado = false; // até a casca dizer que pode
    const real = window.SomRevelacao;
    if (real) {
      // o som só chega ao `revelacao-som.js` enquanto a casca deixa; o relógio (GIRO, planejar) e o que cala passam sempre (a animação é a mesma, só muda o áudio)
      const sempre = new Set(["GIRO", "planejar", "resolucao", "parar", "pararAmbiente", "pararAntecipacao"]);
      const capa = {};
      for (const [k, v] of Object.entries(real)) capa[k] = typeof v !== "function" || sempre.has(k) ? v : (...a) => { try { return somLigado ? v.apply(real, a) : undefined; } catch (_) { return undefined; } };
      window.SomRevelacao = capa;
    }
  }
  const $ = (id) => document.getElementById(id);
  const som = window.SomRevelacao;
  const tocar = (fn, ...args) => { try { return som && som[fn] ? som[fn](...args) : undefined; } catch (_) { return undefined; } };
  const { ORDEM, NOME, raridadeDe, manifestDe, dormir } = window.RevelacaoInsignia;

  const verso = $("verso"), frente = $("frente"), area = $("area"), grade = $("grade");
  let fila = [], atual = null, leve = false;
  const enviadas = new Set();
  const definirFundo = (cor) => { if (cor && /^#[0-9a-f]{6}$/i.test(cor)) document.documentElement.style.setProperty("--fundo", cor); };

  function dizer(el, nome, linha2) {
    el.textContent = "";
    if (!nome) return;
    const b = document.createElement("b"); b.textContent = nome; el.append(b);
    if (linha2) { const s = document.createElement("small"); s.textContent = linha2; el.append(s); }
  }

  function avisarVistas(ids) {
    const novas = ids.filter((id) => id && !enviadas.has(id));
    if (!novas.length) return;
    novas.forEach((id) => enviadas.add(id));
    enviar({ tipo: "vista", ids: novas });
  }

  /* O efeito novo da revelação (revelacao-efeito.js): a luz atrás da carta, a poeira e a virada de cada raridade, menos a única (que segue como antes). A música (revelacao-som.js, sem mudança) pergunta ao motor quando a
     frente aparece; no efeito novo é o instante do FLASH, contado do começo do giro (a virada de cada raridade menos o giro do verso), para a progressão resolver exatamente nele. A única mantém a tabela do motor. */
  const efeito = window.RevelacaoEfeito.criar({ area, frente, palco: document.querySelector(".palco"), leve });
  { const original = window.MotorInsignia.momentoDaFrente, giro = ((window.SomRevelacao && window.SomRevelacao.GIRO) || 0.22) * 1000;
    window.MotorInsignia.momentoDaFrente = (r) => (r === "unica" ? original(r) : Math.max(0, window.RevelacaoEfeito.VIRADA(r) - giro) / 1000); }

  const nucleo = window.RevelacaoInsignia.criar({
    verso, frente, leve, enviar, efeito,
    aoComecar() { $("dica").textContent = ""; },
    aoFalhar(it) {
      dizer($("rotulo"), it.nome, "Não deu para mostrar esta insígnia. Ela continua entre as novas.");
      $("proxima").hidden = fila.length === 0;
    },
    aoFrente(it, r) {
      avisarVistas([it.id]); // virou: a insígnia deixa de ser nova (rede falhando só vai ao log no app, a insígnia fica pendente)
      $("dica").textContent = "";
      dizer($("rotulo"), it.nome, NOME[r] + (it.frase ? " · " + it.frase : ""));
      verso.setAttribute("aria-label", it.nome);
    },
    aoPouso() {
      $("proxima").hidden = fila.length === 0;
      if (fila.length === 0) $("todas").hidden = true;
    },
  });

  // mostra só uma das três coisas: a insígnia de costas/virada, a grade do "Virar todas" ou nada
  function mostrar(modo) {
    area.style.display = modo === "insignia" ? "" : "none";
    grade.classList.toggle("on", modo === "grade");
  }

  // ---- uma insígnia de cada vez, da mais comum para a mais rara: a melhor fica por último
  function proxima() {
    nucleo.parar(); mostrar("insignia"); nucleo.destruirInsignia();
    $("rotulo").textContent = ""; $("proxima").hidden = true;
    if (!fila.length) { atual = null; nucleo.zerar(); fechar(); return; }
    atual = fila.shift();
    nucleo.preparar(fila[0]);
    const resto = fila.length;
    $("monte").textContent = "";
    for (let i = Math.min(resto, 3); i > 0; i--) { // o montinho: insígnias por baixo da que está virada para cima
      const s = document.createElement("div"); s.className = "sombra";
      s.style.transform = "translate(" + i * 5 + "px, " + i * 5 + "px) rotate(" + i * 1.5 + "deg)"; $("monte").append(s);
    }
    $("todas").hidden = resto === 0;
    nucleo.apresentar(atual); // o verso volta ao começo; a frente é decodificada e pré-montada atrás dele
    $("dica").textContent = (resto ? resto + 1 + " insígnias novas · " : "") + "Clique para virar";
    verso.setAttribute("aria-label", "Insígnia nova, de costas. Clique para virar");
    verso.focus();
  }

  // "Virar todas": uma grade de insígnias já viradas, sem efeitos, e um toque só da música, o da melhor
  function virarTodas() {
    const pendentes = fila.slice();
    if (atual && !nucleo.virada) pendentes.unshift(atual);
    nucleo.parar(); nucleo.destruirInsignia();
    atual = null; nucleo.zerar(); fila = [];
    if (!pendentes.length) return;
    const melhor = pendentes.reduce((a, b) => (ORDEM.indexOf(raridadeDe(b)) > ORDEM.indexOf(raridadeDe(a)) ? b : a));
    tocar("parar"); // corta a música da insígnia que estava virando, para não somar com a da melhor
    tocar("revelar", raridadeDe(melhor), 0);
    mostrar("grade"); grade.textContent = "";
    $("dica").textContent = ""; $("rotulo").textContent = "";
    $("todas").hidden = true; $("proxima").hidden = true;
    for (const it of pendentes) {
      const d = document.createElement("div"); d.className = "m";
      const h = document.createElement("div"); d.append(h);
      const m = manifestDe(it);
      if (m) { try { window.MotorInsignia.montar(h, m, it.base || "", { leve: true, animarSempre: true }); } catch (e) { enviar({ tipo: "erro", texto: String((e && e.message) || e) }); } }
      const n = document.createElement("small"); n.textContent = it.nome; d.append(n);
      const q = document.createElement("small"); q.textContent = NOME[raridadeDe(it)]; d.append(q);
      grade.append(d);
    }
    avisarVistas(pendentes.map((it) => it.id));
  }

  function encerrar() { nucleo.parar(); nucleo.destruirInsignia(); tocar("parar"); enviar({ tipo: "fechar" }); }

  // Hospedada: a insígnia virada que está de saída (Próxima, Fechar, Esc) é entregue à casca, que a leva ao bolso (a casca responde "seguir" assim que a carta de voo está no lugar dela; sem resposta em 450 ms segue sozinha)
  const entregues = new Set();
  let esperaSeguir = null;
  function entregarAtual() {
    if (!hospedada || !atual || !nucleo.virada || entregues.has(atual.id)) return Promise.resolve();
    entregues.add(atual.id);
    const r = area.getBoundingClientRect();
    enviar({ tipo: "voar", id: atual.id, x: r.left, y: r.top, w: r.width, h: r.height });
    return new Promise((ok) => { const t = setTimeout(() => { esperaSeguir = null; ok(); }, 450); esperaSeguir = () => { clearTimeout(t); esperaSeguir = null; ok(); }; });
  }
  function fechar() { if (hospedada) entregarAtual().then(encerrar); else encerrar(); }
  function seguir() { if (hospedada) { $("proxima").disabled = true; entregarAtual().then(() => { $("proxima").disabled = false; proxima(); }); } else proxima(); }

  function iniciar(d) {
    definirFundo(d.fundo);
    leve = !!d.leve;
    nucleo.definirLeve(leve); efeito.definirLeve(leve);
    const itens = Array.isArray(d.itens) ? d.itens.filter((x) => x && typeof x.id === "string") : [];
    // a mais comum primeiro, a melhor por último (a ordem estável preserva a que o app mandou entre iguais)
    fila = itens.map((it, i) => ({ it, i })).sort((a, b) => ORDEM.indexOf(raridadeDe(a.it)) - ORDEM.indexOf(raridadeDe(b.it)) || a.i - b.i).map((x) => x.it);
    if (!fila.length) { fechar(); return; }
    // a lente WebGL do Costura sobe em etapas curtas antes da primeira insígnia ser apresentada (a primeira lente da página custava de 0,4 a 0,9 s numa só tarefa)
    // (só fora do modo leve e do movimento reduzido do Windows, o contrato do aquecerLente; o fichario.js faz o mesmo com o leve() dele)
    const reduz = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    if (!leve && !reduz && window.MotorCostura && window.MotorCostura.aquecerLente && fila.some((it) => it.manifest && it.manifest.lente)) setTimeout(() => window.MotorCostura.aquecerLente(), 0);
    document.title = fila.length === 1 ? "Insígnia nova" : "Insígnias novas";
    proxima();
  }

  // o clique na carta começa a revelação; durante o efeito novo, outro clique (na carta de costas ou na frente) adianta tudo para o fim
  const tocouNaCarta = () => { if (nucleo.clicar() === false) nucleo.adiantar(); };
  verso.addEventListener("click", tocouNaCarta);
  frente.addEventListener("click", () => nucleo.adiantar());
  verso.addEventListener("keydown", (e) => { if (e.key === "Enter" || e.key === " ") { e.preventDefault(); tocouNaCarta(); } });
  $("proxima").addEventListener("click", seguir);
  $("todas").addEventListener("click", virarTodas);
  $("fechar").addEventListener("click", fechar);
  document.addEventListener("keydown", (e) => { if (e.key === "Escape") { e.preventDefault(); fechar(); } });
  for (const nome of ["contextmenu", "dragstart", "selectstart"]) document.addEventListener(nome, (e) => e.preventDefault());
  window.addEventListener("error", (e) => enviar({ tipo: "erro", texto: String(e.message || "erro") }));

  const receber = (d) => {
    if (!d || typeof d !== "object") return;
    if (d.tipo === "revelacao") { if (hospedada) somLigado = !!d.som; iniciar(d); }
    else if (d.tipo === "fundo") definirFundo(d.fundo);
    else if (!hospedada) return;
    else if (d.tipo === "seguir") { if (esperaSeguir) esperaSeguir(); }
    else if (d.tipo === "fechar") fechar();
    else if (d.tipo === "som") { somLigado = !!d.ligado; if (!somLigado) tocar("parar"); }
  };
  if (hospedada) window.addEventListener("message", (e) => { if (e.source === window.parent) receber(e.data); });
  else if (ponte) ponte.addEventListener("message", (e) => receber(e.data));
  enviar({ tipo: "iniciada" });
})();

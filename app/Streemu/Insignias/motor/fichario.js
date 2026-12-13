/* Página do fichário de insígnias (spec 042, seção 15.3). O app manda os dados com PostWebMessageAsJson depois do "iniciada":
     { tipo: "fichario", bolsos: [...], porPagina, contador, coletadas, total, novas, leve, tema }   desenha (ou redesenha) as páginas
       bolso coletada: { estado: "coletada", id, nome, raridade, emUso, mini: { urls, solo } }
       bolso nova:     { estado: "nova" }                      só o verso: nunca id, nome, arte nem raridade (sem spoiler, 15.1)
       bolso faltando: { estado: "faltando", dica }
       bolso especial: { estado: "especial", texto }
     { tipo: "insignia", item: { id, nome, frase, raridade, base, manifest }, emUso, leve, som }         abre a insígnia grande de uma coletada; som = a opção de sons do app deixa tocar
       (só a única usa: o ambiente "nuvens passando" da revelação, sem a música, assim que ela aparece; mudo no modo leve; spec 042, 14.4)
     { tipo: "revelar", itens: [{ posicao, item: { id, nome, frase, raridade, base, manifest } }], leve }   o app respondeu ao clique numa nova: só agora a página
       conhece a insígnia (sem spoiler, 15.1). "posicao" é o lugar do bolso no catálogo; várias vêm na ordem em que viram (da mais comum para a melhor). itens vazio = o app recusou
     { tipo: "leve", leve: bool }   { tipo: "tema", tema: {...} }
   A página responde ao app com { tipo: "iniciada" | "abrir" (id) | "usar" (id) | "virar" (posicao, ou todas: true) | "vista" (ids) | "erro", texto? }.
   "virar" é o clique numa insígnia nova (ou em "Virar todas"); "vista" sai quando a frente da insígnia aparece, e só então o app marca a insígnia como vista (Esc antes disso a deixa nova).
   A revelação (spec 042, 15.4; spec 043, passo 4) acontece aqui mesmo, por cima do fichário, com o núcleo revelacao-insignia.js da janela de revelação; "Rever a abertura" na insígnia
   grande repete a animação sem mandar nada ao app. Esc fecha a revelação ou a insígnia grande; ← → e a roda do mouse folheiam. Animações só com transform e opacity. */
(function () {
  "use strict";
  const ponte = window.chrome && window.chrome.webview;
  const enviar = (msg) => { try { if (ponte) ponte.postMessage(msg); } catch (_) { /* o app já fechou a página */ } };
  const $ = (id) => document.getElementById(id);
  const reduz = window.matchMedia("(prefers-reduced-motion: reduce)");

  const NOME = { comum: "Comum", incomum: "Incomum", rara: "Rara", ultrarara: "Ultrarara", unica: "Única" };
  const COR = { comum: "#d8dde6", incomum: "#7fe39a", rara: "#6fb6ff", ultrarara: "#d58bff", unica: "#7dffd6" };
  // a raridade vem de fora como `única` (com acento) ou como a chave interna `unica`; a normalização é a do motor (um ponto só)
  const raridadeDe = (r) => { const k = window.MotorInsignia.chaveDaRaridade(r); return NOME[k] ? k : "comum"; };
  const plural = (n) => (n === 1 ? "1 insígnia nova" : n + " insígnias novas");

  let dados = null, pag = 0, rodaEm = 0, leveDoApp = false;
  let aberta = null; // { id, item, insígnia, gatilho } enquanto a insígnia grande está aberta
  let revelando = null; // a revelação em andamento (mais abaixo)
  let leveRev = false;  // "Animações leves" do app: só ela encurta a revelação e o "Rever a abertura" (spec 042, 14.7)
  let pedindo = 0;      // quando a pessoa clicou numa nova e o app ainda não respondeu

  function el(tag, cls, texto) {
    const e = document.createElement(tag);
    if (cls) e.className = cls;
    if (texto != null) e.textContent = texto;
    return e;
  }
  function definirTema(t) {
    if (!t || typeof t !== "object") return;
    const mapa = { fundo: "--fundo", painel: "--painel", borda: "--borda", texto: "--texto", mudo: "--mudo", destaque: "--destaque", sobreDestaque: "--sobre" };
    const raiz = document.documentElement.style;
    for (const [k, v] of Object.entries(mapa)) if (typeof t[k] === "string" && /^#[0-9a-f]{6}$/i.test(t[k])) raiz.setProperty(v, t[k]);
  }
  const som = window.SomRevelacao;
  const tocar = (fn, ...args) => { try { return som && som[fn] ? som[fn](...args) : undefined; } catch (_) { return undefined; } };
  const leve = () => leveDoApp || reduz.matches;
  // aquece a lente WebGL do Costura (contexto + shader) com a página parada: a primeira lente da página custava de 0,4 a 0,9 s numa só tarefa (ver "Aquecimento da lente" no motor-costura.js)
  const aquecerLente = (ocioso) => {
    if (!window.MotorCostura || !window.MotorCostura.aquecerLente) return;
    const f = () => window.MotorCostura.aquecerLente();
    if (ocioso && window.requestIdleCallback) window.requestIdleCallback(f, { timeout: 1500 }); else setTimeout(f, ocioso ? 400 : 0);
  };
  function aplicarLeve() {
    document.documentElement.classList.toggle("leve", leve());
    if (aberta && aberta.insignia) aberta.insignia.definirLeve(leve());
    ambiente();
  }
  if (reduz.addEventListener) reduz.addEventListener("change", aplicarLeve);

  // ------------------------------------------------------------------ bolsos

  function miniatura(b) {
    const m = el("span", "mini" + (b.mini && b.mini.solo ? " solo" : ""));
    m.style.setProperty("--r", COR[raridadeDe(b.raridade)]);
    for (const u of (b.mini && b.mini.urls) || []) {
      const i = el("img"); i.alt = ""; i.decoding = "async"; i.src = u; m.append(i);
    }
    return m;
  }

  function bolso(b, idx) {
    if (!b) return el("div", "bolso vazio");
    if (b.estado === "coletada") {
      const x = el("button", "bolso col");
      x.type = "button"; x.dataset.id = b.id;
      x.setAttribute("aria-label", b.nome + ", " + NOME[raridadeDe(b.raridade)] + (b.emUso ? ", no seu nome" : "") + ". Clique para ver a insígnia");
      if (b.emUso) x.append(el("span", "selo", "No seu nome"));
      x.append(miniatura(b), el("span", "rotulo", b.nome));
      x.addEventListener("click", () => enviar({ tipo: "abrir", id: b.id }));
      return x;
    }
    if (b.estado === "nova") {
      const x = el("button", "bolso nova");
      x.type = "button";
      x.setAttribute("aria-label", "Insígnia nova, de costas. Clique para virar");
      const m = el("span", "mini verso"); m.append(el("span", "halo"));
      x.append(m, el("span", "etq", "Nova"));
      x.addEventListener("click", () => pedirVirada(idx));
      return x;
    }
    const esp = b.estado === "especial";
    const x = el("div", "bolso falta" + (esp ? " esp" : ""));
    const texto = esp ? (b.texto || "Especial") : (b.dica || "Ainda não conquistada");
    x.setAttribute("role", "img");
    x.setAttribute("aria-label", (esp ? "Insígnia especial, ainda não sua. " : "Insígnia a conquistar. ") + texto);
    const m = el("span", "mini verso"); m.append(el("span", "q", esp ? "✦" : "?"));
    x.append(m, el("span", "rotulo", texto));
    return x;
  }

  function paginas() {
    const por = Math.max(1, dados.porPagina | 0), total = Math.max(1, Math.ceil(dados.bolsos.length / por));
    return Array.from({ length: total }, (_, i) => dados.bolsos.slice(i * por, (i + 1) * por));
  }

  function posicionar() {
    const fs = $("pags").children;
    for (let i = 0; i < fs.length; i++) {
      fs[i].className = "folha" + (i < pag ? " fora-esq" : i > pag ? " fora-dir" : "");
      fs[i].inert = i !== pag; // só os bolsos da página de agora recebem foco e leitor de tela
    }
    const bs = $("bol").children;
    for (let i = 0; i < bs.length; i++) bs[i].className = i === pag ? "on" : "";
    $("ant").disabled = pag === 0;
    $("prox").disabled = pag >= fs.length - 1;
  }

  function desenhar() {
    if (!dados) return;
    const por = Math.max(1, dados.porPagina | 0), ps = paginas();
    pag = Math.min(pag, ps.length - 1);
    const pags = $("pags"); pags.textContent = "";
    for (const [pi, p] of ps.entries()) {
      const f = el("div", "folha");
      for (let i = 0; i < por; i++) f.append(bolso(p[i], pi * por + i));
      pags.append(f);
    }
    const bol = $("bol"); bol.textContent = "";
    if (ps.length > 1) ps.forEach((_, i) => {
      const b = el("button"); b.type = "button"; b.setAttribute("aria-label", "Página " + (i + 1));
      b.addEventListener("click", () => ir(i - pag));
      bol.append(b);
    });
    $("cont").textContent = dados.contador;
    $("barra").style.transform = "scaleX(" + (dados.total ? dados.coletadas / dados.total : 0) + ")";
    $("avisoTxt").textContent = dados.novas > 0 ? plural(dados.novas) + " · clique para virar" : "";
    $("virarTodas").hidden = dados.novas < 2;
    $("aviso").hidden = dados.novas <= 0;
    posicionar();
    aplicarVoando();
    if (aberta) atualizarBotao();
    if (revelando) atualizarBotaoRev();
  }

  function ir(d) {
    if (!dados || aberta || revelando) return;
    const n = Math.max(0, Math.min($("pags").children.length - 1, pag + d));
    if (n === pag) return;
    pag = n; posicionar();
  }

  // ------------------------------------------------------------------ insígnia grande

  const emUsoDe = (id) => !!(dados && dados.bolsos.some((b) => b.estado === "coletada" && b.id === id && b.emUso));
  function atualizarBotao() {
    const usar = $("gUsar"), uso = emUsoDe(aberta.id);
    usar.textContent = uso ? "✓ Em uso" : "Usar no meu nome";
    usar.disabled = uso;
  }

  // Ambiente da carta única: entra quando ela aparece (aqui sem abertura) e sai ao fechar ou no modo leve. Falha de áudio nunca quebra a página.
  function ambiente() {
    const som = window.SomRevelacao;
    if (!som) return;
    try {
      if (aberta && aberta.som && aberta.unica && !leve()) som.ambiente(0);
      else som.pararAmbiente();
    } catch (_) { /* sem som, o fichário segue */ }
  }

  function abrirInsignia(d) {
    const it = d && d.item;
    if (!it || !it.manifest || !window.MotorInsignia || !dados) return;
    if (aberta) fecharInsignia(false);
    const r = raridadeDe(it.raridade);
    const m = Object.assign({}, it.manifest, { raridade: r, cor: it.manifest.cor || COR[r] });
    $("grande").style.setProperty("--r", COR[r]);
    $("gRar").textContent = NOME[r];
    $("gNome").textContent = it.nome || "";
    $("gFrase").textContent = it.frase || "";
    $("insignia").textContent = "";
    for (const x of [$("veu"), $("grande")]) x.hidden = false; // antes de montar: o motor mede a largura da insígnia, e escondida ela mede zero
    let insignia = null;
    if (!leve() && m.lente) aquecerLente(false); // se o aquecimento da grade ainda não rodou, começa já (é uma promessa só)
    try { insignia = window.MotorInsignia.montar($("insignia"), m, it.base || "", { leve: leve() }); }
    catch (e) { for (const x of [$("veu"), $("grande")]) x.hidden = true; enviar({ tipo: "erro", texto: String((e && e.message) || e) }); return; }
    // a insígnia de um bolso já guardado não repete a abertura (isso é o "Rever a abertura", abaixo): aparece pronta e inclina com o mouse
    aberta = { id: it.id, item: it, insignia, gatilho: document.activeElement, unica: r === "unica", som: d.som === true };
    ambiente();
    atualizarBotao();
    requestAnimationFrame(() => { $("veu").classList.add("on"); $("grande").classList.add("on"); });
    ($("gUsar").disabled ? $("gVoltar") : $("gUsar")).focus();
  }

  function fecharInsignia(devolverFoco, manterVeu) {
    if (!aberta) return;
    const { insignia, gatilho } = aberta;
    aberta = null;
    ambiente();
    $("grande").classList.remove("on");
    $("grande").hidden = true;
    if (!manterVeu) { $("veu").classList.remove("on"); $("veu").hidden = true; }
    try { insignia.destruir(); } catch (_) { /* já destruída */ }
    $("insignia").textContent = "";
    if (devolverFoco !== false && gatilho && gatilho.isConnected && gatilho.focus) gatilho.focus();
  }

  $("gUsar").addEventListener("click", () => { if (aberta && !$("gUsar").disabled) enviar({ tipo: "usar", id: aberta.id }); });
  $("gVoltar").addEventListener("click", () => fecharInsignia());
  $("veu").addEventListener("click", () => fecharInsignia());
  $("grande").addEventListener("click", (e) => { if (e.target === $("grande")) fecharInsignia(); });
  $("gRever").addEventListener("click", () => reverAbertura());

  // ------------------------------------------------------------------ revelação de insígnia nova e "Rever a abertura" (spec 042, 15.4; spec 043, passo 4)
  /* A insígnia de uma insígnia nova sobe do bolso até o centro, a antecipação de 1,4 s acontece ali, a insígnia vira e aparecem nome, raridade, frase, "Usar no meu nome" e "Guardar no
     fichário" (a insígnia volta ao bolso, que já é de uma insígnia guardada). É o mesmo núcleo da janela de revelação (revelacao-insignia.js): mesma antecipação, virada, música e
     pré-montagem da frente. O app só manda a insígnia depois do clique (a página nunca a conhece antes), e a página só avisa "vista" quando a frente aparece: Esc antes disso
     devolve a insígnia ao bolso ainda nova. Com várias novas, "Virar todas" mostra uma de cada vez, da mais comum para a melhor, e cada uma é guardada para ver a próxima. */
  const rev = $("rev"), revInfo = $("revInfo");
  let nucleo = null;
  const dormir = (ms) => new Promise((r) => setTimeout(r, ms));
  const porPag = () => Math.max(1, (dados && dados.porPagina) | 0);
  const bolsoEm = (pos) => {
    const f = $("pags").children[Math.floor(pos / porPag())];
    return (f && f.children[pos % porPag()]) || null;
  };
  // espera o fim da transição de transform (ou o prazo, se ela não rodar: aba escondida, modo leve)
  const esperarTransicao = (e, ms) => new Promise((ok) => {
    const fim = () => { e.removeEventListener("transitionend", ao); clearTimeout(t); ok(); };
    const ao = (ev) => { if (ev.target === e && ev.propertyName === "transform") fim(); };
    const t = setTimeout(fim, ms);
    e.addEventListener("transitionend", ao);
  });

  // o bolso cuja insígnia está no ar fica escondido até ela pousar (e depois de cada redesenho, que recria os bolsos)
  function aplicarVoando() {
    for (const b of $("pags").querySelectorAll(".bolso.voando")) b.classList.remove("voando");
    if (revelando && revelando.pos != null && revelando.voando) { const b = bolsoEm(revelando.pos); if (b) b.classList.add("voando"); }
  }

  function pedirVirada(pos) {
    if (revelando || aberta || (pedindo && Date.now() - pedindo < 4000)) return;
    pedindo = Date.now();
    enviar(pos === -1 ? { tipo: "virar", todas: true } : { tipo: "virar", posicao: pos });
  }

  function nucleoDaRevelacao() {
    if (nucleo) return nucleo;
    nucleo = window.RevelacaoInsignia.criar({
      verso: $("revVerso"), frente: $("revFrente"), enviar,
      aoComecar() { $("revDica").classList.remove("on"); },
      aoFalhar(it) {
        if (!revelando) return;
        $("rRar").textContent = ""; $("rNome").textContent = it.nome || ""; $("rFrase").textContent = "Não deu para mostrar esta insígnia. Ela continua entre as novas.";
        configurarBotoes(true);
        mostrarInfo();
      },
      aoFrente(it, r) {
        const R = revelando;
        if (!R) return;
        R.frenteOn = true;
        if (R.modo === "nova") enviar({ tipo: "vista", ids: [it.id] }); // virou: a insígnia deixa de ser nova (rede falhando só vai ao log no app)
        $("rRar").textContent = NOME[r]; revInfo.style.setProperty("--r", COR[r]);
        $("rNome").textContent = it.nome || ""; $("rFrase").textContent = it.frase || "";
        configurarBotoes(false);
        mostrarInfo();
      },
    });
    return nucleo;
  }

  function mostrarInfo() {
    revInfo.inert = false; revInfo.classList.add("on");
    $("rGuardar").focus();
  }

  function configurarBotoes(falhou) {
    const R = revelando;
    const resto = R.modo === "nova" && R.todas && R.i + 1 < R.itens.length;
    $("rUsar").hidden = falhou;
    $("rRever").hidden = R.modo !== "rever" || falhou;
    $("rGuardar").textContent = R.modo === "rever" ? "Voltar ao fichário" : resto ? "Guardar e virar a próxima" : "Guardar no fichário";
    atualizarBotaoRev();
  }

  function atualizarBotaoRev() {
    const R = revelando;
    if (!R) return;
    const uso = R.usou || emUsoDe(R.itens[R.i].item.id);
    $("rUsar").textContent = uso ? "✓ Em uso" : "Usar no meu nome";
    $("rUsar").disabled = uso;
  }

  function iniciarRevelacao(d) {
    if (!window.RevelacaoInsignia || !dados) return;
    const itens = (Array.isArray(d.itens) ? d.itens : []).filter((x) => x && x.item && typeof x.item.id === "string" && x.item.manifest && (x.posicao == null || Number.isInteger(x.posicao)));
    if (!itens.length || revelando) return;
    if (aberta) fecharInsignia(false, true);
    if (!d.leve && itens.some((x) => x.item.manifest.lente)) aquecerLente(false);
    revelando = { itens, i: 0, modo: d.modo === "rever" ? "rever" : "nova", todas: itens.length > 1, leve: !!d.leve, tok: 0, pos: null, voando: false, frenteOn: false, saindo: false, usou: false, gatilho: document.activeElement };
    seguir();
  }

  // começa (ou continua com) a insígnia de agora; uma falha inesperada só vai ao log do app e a revelação fecha, nunca trava a página
  function seguir() {
    mostrarAtual().catch((e) => { enviar({ tipo: "erro", texto: String((e && e.message) || e) }); if (revelando) encerrar(); });
  }

  async function mostrarAtual() {
    const R = revelando, { posicao, item } = R.itens[R.i];
    const tok = ++R.tok, n = nucleoDaRevelacao();
    R.pos = posicao == null ? null : posicao; R.frenteOn = false; R.saindo = false; R.usou = false; R.voando = false;
    n.definirLeve(R.leve);
    rev.classList.toggle("leve-r", R.leve);
    revInfo.classList.remove("on"); revInfo.inert = true;
    $("revDica").classList.remove("on");
    $("rUsar").hidden = true; $("rRever").hidden = true;
    $("rRar").textContent = ""; $("rNome").textContent = ""; $("rFrase").textContent = "";
    $("app").inert = true;
    $("veu").hidden = false; rev.hidden = false; // antes de montar: o motor mede a largura da insígnia, e escondida ela mede zero
    requestAnimationFrame(() => $("veu").classList.add("on"));
    if (R.pos != null && !R.leve) await irParaOBolso(R.pos);
    if (revelando !== R || R.tok !== tok) return;
    n.destruirInsignia();
    n.apresentar(item); // a frente é decodificada e pré-montada no centro, com a insígnia parada (sem transform nenhum: o motor mede o tamanho aqui)
    if (R.itens[R.i + 1]) n.preparar(R.itens[R.i + 1].item); // a próxima do "Virar todas" já vai sendo decodificada
    if (R.pos != null && !R.leve) { R.voando = true; aplicarVoando(); await voar(R.pos); }
    if (revelando !== R || R.tok !== tok) return;
    // o portão: só começa a antecipação com a frente pronta (normalmente já está; "Preparando sua insígnia…" só aparece se passar de 300 ms)
    const aviso = setTimeout(() => { $("revDica").textContent = "Preparando sua insígnia…"; $("revDica").classList.add("on"); }, 300);
    await Promise.race([n.pronta(), dormir(8000)]);
    clearTimeout(aviso); $("revDica").classList.remove("on");
    if (revelando !== R || R.tok !== tok || R.saindo) return;
    n.clicar();
  }

  // a página do fichário onde está o bolso (a ordem do "Virar todas" pode ir de uma página a outra)
  async function irParaOBolso(pos) {
    const alvo = Math.floor(pos / porPag());
    if (alvo === pag) return;
    pag = alvo; posicionar();
    await dormir(480);
  }

  // o verso sobe do bolso até o centro: um elemento do tamanho do alvo, movido só por transform; a insígnia de verdade espera no centro, quase transparente
  async function voar(pos) {
    const b = bolsoEm(pos), mini = b ? b.querySelector(".mini") : null;
    const para = $("revArea").getBoundingClientRect();
    if (!mini || !para.width) return;
    const de = mini.getBoundingClientRect();
    rev.classList.add("voando");
    const v = el("div", "voo rc"), vv = el("div", "verso"); vv.append(el("div", "face")); v.append(vv);
    v.style.cssText = "left:" + para.left + "px;top:" + para.top + "px;width:" + para.width + "px;height:" + para.height + "px;transition:none;transform:translate(" +
      (de.left + de.width / 2 - para.left - para.width / 2) + "px," + (de.top + de.height / 2 - para.top - para.height / 2) + "px) scale(" + (de.width / para.width) + ")";
    rev.append(v);
    v.getBoundingClientRect(); // fixa o ponto de partida antes de ligar a transição
    v.style.transition = ""; v.style.transform = "none";
    await esperarTransicao(v, 700);
    rev.classList.remove("voando"); v.remove();
  }

  // Esc, "Guardar no fichário" e "Voltar ao fichário"
  async function guardar(continuar) {
    const R = revelando;
    if (!R || R.saindo) return;
    R.saindo = true; R.tok++;
    const proxima = continuar !== false && R.modo === "nova" && R.i + 1 < R.itens.length;
    nucleo.parar(); tocar("parar");
    revInfo.classList.remove("on"); revInfo.inert = true;
    const b = R.modo === "nova" && R.frenteOn && !R.leve && R.pos != null ? bolsoEm(R.pos) : null, mini = b ? b.querySelector(".mini") : null;
    if (mini) {
      // a insígnia volta ao bolso: o mesmo trajeto ao contrário, só por transform
      const a = $("revCaixa"), de = a.getBoundingClientRect(), para = mini.getBoundingClientRect();
      $("veu").classList.remove("on");
      a.classList.add("revSai");
      a.style.transform = "translate(" + (para.left + para.width / 2 - de.left - de.width / 2) + "px," + (para.top + para.height / 2 - de.top - de.height / 2) + "px) scale(" + (para.width / de.width) + ")";
      await esperarTransicao(a, 700);
    }
    if (revelando !== R) return;
    R.voando = false;
    if (proxima) { limparCaixa(); R.i++; seguir(); return; }
    encerrar();
  }

  function limparCaixa() {
    const a = $("revCaixa");
    a.classList.remove("revSai"); a.style.transform = "";
    if (nucleo) nucleo.destruirInsignia();
    for (const v of rev.querySelectorAll(".voo")) v.remove();
    rev.classList.remove("voando");
  }

  // fecha a revelação (o app não é avisado de nada além do que já foi dito: "vista" só saiu se a frente chegou a aparecer)
  function encerrar() {
    const R = revelando;
    revelando = null; pedindo = 0;
    limparCaixa();
    if (nucleo) { nucleo.parar(); nucleo.zerar(); }
    rev.hidden = true; rev.classList.remove("leve-r");
    $("veu").classList.remove("on"); $("veu").hidden = true;
    revInfo.classList.remove("on"); revInfo.inert = true;
    $("app").inert = false;
    aplicarVoando();
    const alvo = R && R.pos != null ? bolsoEm(R.pos) : null;
    const foco = alvo && alvo.focus ? alvo : R && R.gatilho;
    if (foco && foco.isConnected && foco.focus) foco.focus();
  }

  function sair() {
    const R = revelando;
    if (!R || R.saindo) return;
    if (R.frenteOn) { guardar(false); return; }
    // ainda de costas: a insígnia some e a insígnia continua nova
    R.saindo = true; R.tok++;
    if (nucleo) nucleo.parar();
    tocar("parar");
    encerrar();
  }

  // "Rever a abertura": a insígnia grande de uma coletada volta ao centro, de costas, e repete a experiência inteira; nada muda no estado (o app não é avisado de nada)
  function reverAbertura() {
    if (aberta) {
      const it = aberta.item;
      fecharInsignia(false, true);
      iniciarRevelacao({ itens: [{ posicao: null, item: it }], modo: "rever", leve: leveRev });
    } else if (revelando && revelando.modo === "rever" && !revelando.saindo) {
      const R = revelando, it = R.itens[0].item, gatilho = R.gatilho;
      R.saindo = true; R.tok++;
      nucleo.parar(); tocar("parar");
      limparCaixa(); revelando = null;
      iniciarRevelacao({ itens: [{ posicao: null, item: it }], modo: "rever", leve: leveRev });
      if (revelando) revelando.gatilho = gatilho;
    }
  }

  $("rUsar").addEventListener("click", () => {
    const R = revelando;
    if (!R || $("rUsar").disabled) return;
    enviar({ tipo: "usar", id: R.itens[R.i].item.id });
    R.usou = true; atualizarBotaoRev();
    if (R.modo === "nova") guardar(false); // como no desenho aprovado: usar já guarda a insígnia no bolso
  });
  $("rGuardar").addEventListener("click", () => guardar());
  $("rRever").addEventListener("click", () => reverAbertura());
  $("virarTodas").addEventListener("click", () => pedirVirada(-1));

  // ------------------------------------------------------------------ entrada

  $("ant").addEventListener("click", () => ir(-1));
  $("prox").addEventListener("click", () => ir(1));
  $("pags").addEventListener("wheel", (e) => {
    e.preventDefault();
    const t = Date.now();
    if (t - rodaEm < 450 || Math.abs(e.deltaY) < 4) return;
    rodaEm = t; ir(e.deltaY > 0 ? 1 : -1);
  }, { passive: false });
  document.addEventListener("keydown", (e) => {
    if (e.key === "Escape") { if (revelando) { e.preventDefault(); sair(); } else if (aberta) { e.preventDefault(); fecharInsignia(); } return; }
    if (aberta || revelando) return;
    if (e.key === "ArrowLeft") { e.preventDefault(); ir(-1); }
    else if (e.key === "ArrowRight") { e.preventDefault(); ir(1); }
  });
  for (const nome of ["contextmenu", "dragstart", "selectstart"]) document.addEventListener(nome, (e) => e.preventDefault());

  if (ponte) {
    ponte.addEventListener("message", (e) => {
      const d = e.data;
      if (!d || typeof d !== "object") return;
      if (d.tipo === "fichario") {
        if (!Array.isArray(d.bolsos)) return;
        definirTema(d.tema); leveDoApp = !!d.leve; leveRev = !!d.leveRevelacao; dados = d; aplicarLeve(); desenhar();
        // há o que revelar (uma nova pode ser a única) ou uma única já coletada (insígnia grande, "Rever a abertura"): aquece a lente em hora ociosa, sem pesar a grade
        if (!leve() && (d.bolsos || []).some((b) => b && (b.estado === "nova" || (b.estado === "coletada" && /^[uú]nica$/i.test(b.raridade || ""))))) aquecerLente(true);
      } else if (d.tipo === "insignia") { leveDoApp = !!d.leve; aplicarLeve(); abrirInsignia(d); }
      else if (d.tipo === "revelar") { pedindo = 0; leveRev = !!d.leve; iniciarRevelacao(d); }
      else if (d.tipo === "leve") { leveDoApp = !!d.leve; aplicarLeve(); }
      else if (d.tipo === "tema") definirTema(d.tema);
    });
  }

  // ganchos só para a vitrine de teste (scripts/vitrine-insignias.ps1): ir a uma página
  window.Fichario = {
    ir: (n) => ir(n - pag),
    virarPrimeira: () => { const i = dados ? dados.bolsos.findIndex((b) => b.estado === "nova") : -1; if (i >= 0) pedirVirada(i); }, // como clicar no primeiro bolso novo
    rever: () => reverAbertura(), // como clicar em "Rever a abertura" na insígnia grande aberta
  };

  window.addEventListener("error", (e) => enviar({ tipo: "erro", texto: String(e.message || "erro") }));
  enviar({ tipo: "iniciada" });
})();

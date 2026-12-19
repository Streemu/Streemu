/* O efeito da revelação de insígnia nova (aprovado em 2026-12-18; protótipo e decisões em web/prototipos/revelacao-efeito.* e docs/rascunhos/revelacao-efeito.md). Substitui o "raio de sol" (.mc-raios,
   o canvas de raios do motor) atrás da carta na rara e na ultrarara, e dá uma luz própria a cada raridade. A única não passa por aqui (revelacao-insignia.js a deixa no caminho de antes).
   Só a janela de revelação o usa (revelacao.html; a casca web a hospeda num iframe). O núcleo (revelacao-insignia.js) chama, nesta ordem, o que acontece com a carta:
     tensao(ms)          a antecipação, IGUAL para todas as raridades (a raridade só aparece no pico): a carta respira para dentro e a poeira é puxada para ela
     silencio(ms)        a espera no verso até a música resolver: a sala escurece um pouco (só fora do modo leve)
     virarFrente(r, ms)  a frente gira de 90 graus a 0 em `ms`, com um passo além do ponto (mola contida)
     pico(r, atraso)     o flash, a onda de choque, o bloom, os anéis, os feixes (rara) ou a aurora (ultrarara), a varredura de foil, a poeira; `atraso` ms a partir de agora
     terminar()          o clique adianta: tudo vai para o fim;  cancelar()  desfaz tudo (próxima carta, fechar)
   Modo leve: sem poeira, feixes, aurora, véu, tremor nem onda de choque; fica o bloom, no máximo um anel e uma varredura, o flash, a sala tingida (mais fraca) e o salto de escala.
   Só transform e opacity animam (Web Animations) e um canvas de poeira com um sprite pré-rasterizado; sem laço de quadros quando não há nada na tela. */
(function (global) {
  "use strict";
  // curvas: saída macia (expo), virada com passada leve do ponto, entrada lenta da antecipação
  const E = { sai: "cubic-bezier(.16,1,.3,1)", vira: "cubic-bezier(.3,.05,.2,1.12)", entra: "cubic-bezier(.5,0,.75,0)", suave: "cubic-bezier(.45,0,.55,1)" };
  /* Por raridade: v = a virada (ms, do início do giro até o flash), resto = o assentamento depois do flash. payoff 1 = rara, 2 = ultrarara (provisória, depende da reformulação). */
  const R = {
    comum:     { cor: "#f3e6d6", cor2: "#fff4e6", v: 380, resto: 620,  bloom: 0.45, aneis: 0, feixes: 0, aurora: 0, varre: 0, poeira: 10, camadas: 1, payoff: 0 },
    incomum:   { cor: "#8fe3b0", cor2: "#d9ffe6", v: 400, resto: 950,  bloom: 0.6,  aneis: 1, feixes: 0, aurora: 0, varre: 1, poeira: 24, camadas: 2, payoff: 0 },
    rara:      { cor: "#7fb8ff", cor2: "#ffd9ef", v: 400, resto: 900,  bloom: 0.8,  aneis: 2, feixes: 1, aurora: 0, varre: 1, poeira: 46, camadas: 3, payoff: 1 },
    ultrarara: { cor: "#d58bff", cor2: "#ffc7e3", v: 420, resto: 1100, bloom: 0.9,  aneis: 2, feixes: 0, aurora: 1, varre: 2, poeira: 70, camadas: 3, payoff: 2, brilhos: 1 },
  };
  const TENSAO = 1500; // a mesma antecipação para todas: o tempo de subida do som (revelacao-som.js)
  const SEGUNDO_PULSO = 720; // ultrarara: o brilhinho final do sino, depois do pouso (revelar: df + durf * 0,45)
  const PROF = [0, 0.55, 0.8, 1.15];
  const TEMAS = (r) => R[r] || R.comum;

  const rng = (s) => () => ((s = (s * 16807) % 2147483647) / 2147483647);

  function criar(o) {
    const area = o.area, frente = o.frente, palco = o.palco;
    let leve = !!o.leve;
    const tela = document.createElement("div"); tela.id = "efeito-tela"; tela.setAttribute("aria-hidden", "true");
    tela.innerHTML = '<canvas id="efeito-poeira"></canvas><div class="ef-veu"></div><div class="ef-inunda"></div>'
      + '<div class="ef-luz"><div class="ef-feixes"><i></i><i></i><i></i><i></i></div><div class="ef-aurora"><i></i><i></i><i></i></div>'
      + '<div class="ef-anel ef-a1"></div><div class="ef-anel ef-a2"></div><div class="ef-bloom"></div><div class="ef-choque"></div><div class="ef-flash"></div></div>';
    document.body.insertBefore(tela, document.body.firstChild);
    const varre = document.createElement("div"); varre.className = "ef-varre"; varre.setAttribute("aria-hidden", "true"); varre.innerHTML = "<i></i>";
    area.appendChild(varre);
    const $ = (s) => tela.querySelector(s);
    const L = { veu: $(".ef-veu"), inunda: $(".ef-inunda"), luz: $(".ef-luz"), feixes: $(".ef-feixes"), aurora: $(".ef-aurora"), a1: $(".ef-a1"), a2: $(".ef-a2"),
      bloom: $(".ef-bloom"), choque: $(".ef-choque"), flash: $(".ef-flash"), varre: varre.firstChild, canvas: $("#efeito-poeira") };
    const cx = L.canvas.getContext("2d");

    // sprite de poeira: um ponto macio desenhado uma vez; cada quadro só faz drawImage
    const sprite = document.createElement("canvas"); sprite.width = sprite.height = 32;
    { const g = sprite.getContext("2d"), r = g.createRadialGradient(16, 16, 0, 16, 16, 16);
      r.addColorStop(0, "rgba(255,248,235,1)"); r.addColorStop(0.35, "rgba(255,235,245,.55)"); r.addColorStop(1, "rgba(255,235,245,0)");
      g.fillStyle = r; g.fillRect(0, 0, 32, 32); }

    let anims = [], animsArea = [], areaAgora = "none", animVeu = null, estado = null, raf = 0, centro = { x: 0, y: 0 }, sementes = [], tensaoPts = [], cfg = null;
    const dim = () => { const d = Math.min(global.devicePixelRatio || 1, 1.5); L.canvas.width = Math.round(innerWidth * d); L.canvas.height = Math.round(innerHeight * d); cx.setTransform(d, 0, 0, d, 0, 0); };
    global.addEventListener("resize", dim); dim();

    function an(el, kf, opc) {
      let a; try { a = el.animate(kf, Object.assign({ fill: "both", easing: "linear" }, opc)); } catch (_) { return null; }
      anims.push(a); return a;
    }
    function posicionar() {
      const b = area.getBoundingClientRect();
      centro = { x: b.left + b.width / 2, y: b.top + b.height / 2 };
      L.luz.style.left = centro.x + "px"; L.luz.style.top = centro.y + "px";
    }
    function tema(r) { cfg = TEMAS(r); tela.style.setProperty("--ef-cor", cfg.cor); tela.style.setProperty("--ef-cor2", cfg.cor2); }

    function desenhar(agora) {
      raf = 0;
      cx.clearRect(0, 0, innerWidth, innerHeight);
      if (!estado) return;
      const t = agora - estado.t0;
      const picou = estado.picoEm !== null && agora >= estado.picoEm;
      let vivo = estado.picoEm === null || !picou; // sem pico ainda, ou a espera do pico: o laço segue
      if (!picou) {
        const A = estado.A, fimT = A + estado.S;
        if (t < fimT + 1) for (const p of tensaoPts) { // puxada para a carta; some dentro dela no silêncio
          const w = Math.min(1, t / A), k = 1.9 - 1.5 * w * w, prof = PROF[p.z], s = 3 + 5 * prof;
          const a = Math.min(w * 1.4, 1) * (t < A ? 1 : Math.max(0, 1 - (t - A) / Math.max(1, estado.S))) * (0.3 + 0.45 * prof);
          if (a <= 0) continue;
          cx.globalAlpha = a; cx.drawImage(sprite, centro.x + p.x * k + Math.sin(p.fase + t / 300) * 4 * prof - s, centro.y + p.y * k - s, s * 2, s * 2);
        }
      } else {
        const d = agora - estado.picoEm; let algum = false;
        for (const p of sementes) {
          const prof = PROF[p.z], s = (3 + 5 * prof) * (p.brilho ? 1.8 : 1);
          if (cfg.payoff) { // empurrada para fora no pico, depois flutua
            const e = 1 - Math.exp(-d / 220), k = 0.45 + 1.25 * e, a = Math.max(0, 1 - d / (900 + p.vida)), sobe = d * 0.03 * prof;
            if (a <= 0) continue; algum = true;
            cx.globalAlpha = a * (0.4 + 0.5 * prof) * (p.brilho ? 0.6 + 0.4 * Math.sin(d / 40 + p.fase) : 1);
            cx.drawImage(sprite, centro.x + p.x * k + Math.sin(p.fase + d / 500) * 6 * prof - s, centro.y + p.y * k - sobe - s, s * 2, s * 2);
          } else { // comum e incomum: sobem devagar e somem
            const u = (d - p.atraso) / p.vida; if (u >= 1) continue; algum = true; if (u <= 0) continue;
            const sobe = (1 - Math.pow(1 - u, 2)) * 90 * prof, saida = 1 + u * 0.25 * prof;
            cx.globalAlpha = Math.sin(Math.PI * u) * (0.35 + 0.5 * prof) * (p.brilho ? 0.6 + 0.4 * Math.sin(u * 30 + p.fase) : 1);
            cx.drawImage(sprite, centro.x + p.x * saida + Math.sin(p.fase + u * 4) * 8 * prof - s, centro.y + p.y * saida - sobe - s, s * 2, s * 2);
          }
        }
        vivo = algum;
      }
      cx.globalAlpha = 1;
      if (vivo) raf = requestAnimationFrame(desenhar);
    }
    const acordar = () => { if (!raf) raf = requestAnimationFrame(desenhar); };

    function limparTudo() {
      for (const a of anims) { try { a.cancel(); } catch (_) { /* já acabou */ } }
      anims = []; animsArea = []; areaAgora = "none"; animVeu = null; cancelAnimationFrame(raf); raf = 0; estado = null; sementes = []; tensaoPts = [];
      cx.clearRect(0, 0, innerWidth, innerHeight);
    }

    return {
      definirLeve(b) { leve = !!b; },
      get tela() { return tela; },
      /** A antecipação (igual para todas): a carta respira para dentro e a poeira é puxada para ela. */
      tensao(ms) {
        limparTudo(); tema("comum"); posicionar();
        const r = rng(7919);
        tensaoPts = leve ? [] : Array.from({ length: 26 }, () => { const ang = r() * Math.PI * 2, raio = 110 + r() * 160; return { z: 1 + Math.floor(r() * 3), x: Math.cos(ang) * raio, y: Math.sin(ang) * raio * 1.2, fase: r() * 6.28 }; });
        estado = { t0: performance.now(), A: ms || TENSAO, S: 0, picoEm: null };
        if (!leve) { areaAgora = "translateY(4px) scale(.965)"; animsArea.push(an(area, [{ transform: "translateY(0) scale(1)" }, { transform: "translateY(4px) scale(.965)" }], { duration: ms || TENSAO, easing: E.vira })); acordar(); }
      },
      /** A espera no verso até a música resolver: a sala escurece um pouco. */
      silencio(ms) {
        if (!estado || leve) return;
        estado.S = ms;
        animVeu = an(L.veu, [{ opacity: 0 }, { opacity: 0.38 }], { duration: Math.max(ms, 200), easing: E.suave });
        areaAgora = "translateY(-6px) scale(1.01)"; animsArea.push(an(area, [{ transform: "translateY(4px) scale(.965)" }, { transform: "translateY(-6px) scale(1.01)" }], { duration: Math.max(ms, 200), easing: E.vira }));
      },
      /** A frente gira de 90 graus a 0 em `ms` e passa um pouco do ponto (rara e ultrarara mais). Termina no flash. */
      virarFrente(r, ms) {
        const c = TEMAS(r), alto = c.payoff ? 1.12 : 1.05, d = Math.max(ms, 1);
        // solta o fôlego da antecipação: as animações de forward da carta saem e a que volta ao normal termina sem deixar fill
        const antes = areaAgora;
        for (const x of animsArea) { try { x && x.cancel(); } catch (_) { /* já acabou */ } }
        animsArea = [];
        if (antes !== "none") an(area, [{ transform: antes }, { transform: "none" }], { duration: 160, easing: E.sai, fill: "none" });
        // a frente: gira de -90 a 0 passando do ponto até o flash e assenta (uma animação só, sem fill depois)
        const T = d + (c.payoff ? 500 : 380);
        const q = (x) => x / T;
        const f = an(frente, [
          { transform: "translateY(-6px) rotateY(-90deg) scale(.97)", offset: 0, easing: E.vira },
          { transform: `translateY(-10px) rotateY(0deg) scale(${alto})`, offset: q(d), easing: E.sai },
          ...(c.payoff ? [{ transform: "translateY(2px) scale(.985)", offset: q(d + 200), easing: E.sai }] : []),
          { transform: "none", offset: 1 },
        ], { duration: T, fill: "backwards" });
        if (f) f.onfinish = () => { try { f.cancel(); } catch (_) { /* já cancelada */ } };
      },
      /** O pico, `atraso` ms a partir de agora: flash, choque, bloom, anéis, feixes ou aurora, varredura e poeira. */
      pico(r, atraso) {
        const c = TEMAS(r), P = Math.max(0, atraso || 0), F = P + (leve ? Math.min(c.resto, 700) : c.resto);
        tema(r); posicionar();
        L.feixes.style.display = c.feixes && !leve ? "" : "none"; L.aurora.style.display = c.aurora && !leve ? "" : "none";
        const segundo = c.payoff === 2 ? SEGUNDO_PULSO : 0;
        if (estado) estado.picoEm = performance.now() + P;
        // véu: a sala volta ao normal junto do flash
        if (!leve) { if (animVeu) { try { animVeu.cancel(); } catch (_) { /* já acabou */ } animVeu = null; } an(L.veu, [{ opacity: 0.38 }, { opacity: 0 }], { delay: Math.max(0, P - 30), duration: 500, easing: E.suave, fill: "both" }); }
        if (c.payoff) {
          const pulsos = leve ? [[P, 1]] : segundo ? [[P, 1], [P + segundo, 0.6]] : [[P, 1]];
          for (const [d, f] of pulsos) {
            an(L.flash, [{ opacity: 0, transform: "scale(.2)" }, { opacity: 0.95 * f, transform: `scale(${0.7 * f + 0.3})`, offset: 0.12 }, { opacity: 0, transform: `scale(${1.3 * f + 0.2})` }], { delay: d - 30, duration: 520, easing: E.sai, fill: "none" });
            if (!leve) an(L.choque, [{ opacity: 0.9 * f, transform: "scale(.3)" }, { opacity: 0, transform: `scale(${1.9 * f + 0.4})` }], { delay: d, duration: 750, easing: E.sai, fill: "none" });
          }
          an(L.inunda, [{ opacity: 0 }, { opacity: leve ? 0.4 : 0.7, offset: 0.1 }, { opacity: 0 }], { delay: P - 20, duration: 900, easing: E.sai, fill: "none" });
          // tremor de câmera curto, que amortece
          if (!leve && palco) an(palco, [{ transform: "none" }, { transform: "translate(-3px,2px)", offset: 0.12 }, { transform: "translate(3px,-1px)", offset: 0.3 }, { transform: "translate(-1.5px,1px)", offset: 0.5 }, { transform: "translate(.6px,0)", offset: 0.75 }, { transform: "none" }], { delay: P, duration: 320, fill: "none" });
        }
        // bloom: abre rápido e assenta num resto quente atrás da carta
        an(L.bloom, [{ opacity: 0, transform: "scale(.4)" }, { opacity: c.bloom, transform: "scale(1)", offset: 0.18, easing: E.sai }, { opacity: c.bloom * 0.32, transform: "scale(1.08)" }], { delay: P - 40, duration: F - P + 40, easing: E.sai });
        for (let i = 0; i < (leve ? Math.min(c.aneis, 1) : c.aneis); i++)
          an([L.a1, L.a2][i], [{ opacity: 0.9, transform: "scale(.35)" }, { opacity: 0, transform: "scale(1.6)" }], { delay: P + i * 140, duration: 900, easing: E.sai });
        if (c.feixes && !leve) an(L.feixes, [{ opacity: 0, transform: "scale(.55) rotate(-4deg)" }, { opacity: 1, transform: "scale(1) rotate(0)", offset: 0.3, easing: E.suave }, { opacity: 0, transform: "scale(1.12) rotate(4deg)" }], { delay: P - 60, duration: F - P + 300, easing: E.sai });
        if (c.aurora && !leve) an(L.aurora, [{ opacity: 0, transform: "scale(.5)" }, { opacity: 0.9, transform: "scale(1)", offset: 0.35, easing: E.sai }, { opacity: 0.6, transform: "scale(1.04)" }], { delay: P + (segundo || 520) - 40, duration: F - P + 600, easing: E.sai });
        for (let i = 0; i < (leve ? Math.min(c.varre, 1) : c.varre); i++)
          an(L.varre, [{ opacity: 0, transform: "translateX(-60%)" }, { opacity: 1, offset: 0.15 }, { opacity: 1, offset: 0.85 }, { opacity: 0, transform: "translateX(60%)" }], { delay: P + 120 + i * (segundo || 520), duration: 620, easing: E.suave, fill: "none" });
        // poeira: semente fixa por raridade; camadas de profundidade (tamanho, velocidade e opacidade diferentes), sem holofote no mouse
        const rnd = rng(7 + Object.keys(R).indexOf(r) * 101);
        sementes = leve ? [] : Array.from({ length: c.poeira }, () => {
          const z = 1 + Math.floor(rnd() * c.camadas), ang = rnd() * Math.PI * 2, raio = 90 + rnd() * 170;
          return { z, x: Math.cos(ang) * raio, y: Math.sin(ang) * raio * 1.2, fase: rnd() * 6.28, atraso: rnd() * 260, vida: 900 + rnd() * 900, brilho: !!c.brilhos && rnd() < 0.18 };
        });
        if (!estado) estado = { t0: performance.now(), A: TENSAO, S: 0, picoEm: performance.now() + P };
        if (sementes.length) acordar();
      },
      /** O clique adianta: tudo vai para o estado final e a poeira some. */
      terminar() { for (const a of anims) { try { a.finish(); } catch (_) { /* animação infinita não termina */ } } sementes = []; tensaoPts = []; cancelAnimationFrame(raf); raf = 0; cx.clearRect(0, 0, innerWidth, innerHeight); },
      cancelar() { limparTudo(); },
      desmontar() { limparTudo(); global.removeEventListener("resize", dim); tela.remove(); varre.remove(); },
    };
  }

  global.RevelacaoEfeito = { criar, R, TENSAO, VIRADA: (r) => (TEMAS(r)).v, RESTO: (r) => (TEMAS(r)).resto };
})(window);

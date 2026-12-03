/* Sons da revelação de insígnia nova (spec 042, 14.5). Tudo sintetizado com Web Audio: sem arquivo, sem download. Tom cozy: seno, madeira, papel e sino macio.
   Mixer único: teto de volume baixo, compressor leve, agudos cortados em 6 kHz e um eco curto e escuro. Falha de áudio nunca derruba a revelação (cada chamada é protegida).
   Uso (revelacao.js):
     SomRevelacao.comecarAntecipacao() / pararAntecipacao()   brilho que acende durante o clique -> virada (igual para todas as raridades)
     SomRevelacao.virar()                                      "fwip" de papel
     SomRevelacao.planejar(raridade)                           { espera, inicio }: quanto a insignia espera no verso e quando a música começa
     SomRevelacao.revelar(raridade, atraso)                    a progressão da raridade, agendada para resolver no momento da frente
     SomRevelacao.ambiente(atraso) / pararAmbiente()           só na única: "nuvens passando"
     SomRevelacao.parar()                                      tudo (a janela vai fechar)
   O momento em que a frente aparece vem do motor (MotorInsignia.momentoDaFrente), nunca de um número solto aqui. */
(function (global) {
  "use strict";

  const GIRO = 0.22; // s: o verso gira até o motor assumir (a transição .virando de revelacao.css)
  const hz = (m) => 440 * Math.pow(2, (m - 69) / 12);

  let ac = null, mestre = null, eco = null, antecipacao = null, amb = null;

  function ctx() {
    if (!ac) {
      ac = new (global.AudioContext || global.webkitAudioContext)();
      mestre = ac.createGain(); mestre.gain.value = 0.22; // teto baixo: o app nunca grita
      const comp = ac.createDynamicsCompressor(); comp.threshold.value = -20; comp.ratio.value = 4;
      const lp = ac.createBiquadFilter(); lp.type = "lowpass"; lp.frequency.value = 6000; // tira o brilho agudo
      mestre.connect(lp).connect(comp).connect(ac.destination);
      // eco curto e escuro: dá a "sala aconchegante"
      eco = ac.createDelay(); eco.delayTime.value = 0.23;
      const fb = ac.createGain(); fb.gain.value = 0.28;
      const ef = ac.createBiquadFilter(); ef.frequency.value = 2200;
      eco.connect(ef).connect(fb).connect(eco);
      const ew = ac.createGain(); ew.gain.value = 0.35; ef.connect(ew).connect(mestre);
    }
    if (ac.state === "suspended") ac.resume();
    return ac;
  }

  function ruido(dur) {
    const b = ac.createBuffer(1, Math.ceil(ac.sampleRate * dur), ac.sampleRate), d = b.getChannelData(0);
    for (let i = 0; i < d.length; i++) d[i] = Math.random() * 2 - 1;
    const s = ac.createBufferSource(); s.buffer = b; return s;
  }

  // piano elétrico de seno: portadora + modulação FM que some rápido (o "tine") + tremolo lento
  function rhodes(f, t, dur, vol) {
    const c = ac.createOscillator(), m = ac.createOscillator(), mg = ac.createGain(), g = ac.createGain();
    c.frequency.value = f; m.frequency.value = f; c.detune.value = (Math.random() - 0.5) * 6;
    mg.gain.setValueAtTime(f * 1.1, t); mg.gain.exponentialRampToValueAtTime(f * 0.02, t + 0.35);
    m.connect(mg).connect(c.frequency);
    g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(vol, t + 0.012);
    g.gain.setTargetAtTime(vol * 0.45, t + 0.02, 0.35); g.gain.setTargetAtTime(0, t + dur - 0.6, 0.25);
    const trem = ac.createOscillator(), tg = ac.createGain(); trem.frequency.value = 4.2; tg.gain.value = vol * 0.12;
    trem.connect(tg).connect(g.gain);
    c.connect(g); g.connect(mestre); g.connect(eco);
    [c, m, trem].forEach((o) => { o.start(t); o.stop(t + dur + 0.2); });
  }

  // voz de seno pura com deslize e vibrato atrasado, como um "ooh" de R&B: a melodia só sobe
  function lead(notas, t0) {
    const o = ac.createOscillator(), g = ac.createGain(), vib = ac.createOscillator(), vg = ac.createGain();
    o.type = "sine"; vib.frequency.value = 5.2; vg.gain.setValueAtTime(0, t0); vib.connect(vg).connect(o.detune);
    g.gain.setValueAtTime(0, t0); o.connect(g); g.connect(mestre); g.connect(eco);
    let fim = t0;
    notas.forEach(([m, dt, dur]) => {
      const t = t0 + dt;
      o.frequency.setTargetAtTime(hz(m), t, 0.035); // deslize curto entre as notas
      g.gain.setTargetAtTime(0.085, t, 0.03);
      vg.gain.setTargetAtTime(0, t, 0.01); vg.gain.setTargetAtTime(14, t + 0.18, 0.15);
      fim = t + dur;
    });
    o.frequency.setValueAtTime(hz(notas[0][0]), t0);
    g.gain.setTargetAtTime(0, fim, 0.3);
    o.start(t0); vib.start(t0); o.stop(fim + 2); vib.stop(fim + 2);
  }

  // celesta/glockenspiel macio: fundamental + parcial inarmônica 2,76 que some rápido
  function sino(f, t, vol) {
    [[1, vol, 1.6], [2.76, vol * 0.35, 0.35], [5.4, vol * 0.12, 0.15]].forEach(([k, v, d]) => {
      const o = ac.createOscillator(), g = ac.createGain(); o.frequency.value = f * k;
      g.gain.setValueAtTime(0, t); g.gain.linearRampToValueAtTime(v, t + 0.004); g.gain.exponentialRampToValueAtTime(0.0005, t + d);
      o.connect(g); g.connect(mestre); g.connect(eco); o.start(t); o.stop(t + d + 0.05);
    });
  }

  // ---- as progressões (Ré maior, vozes fechadas). Comum 1 acorde, incomum ii-I, rara ii-V-I, ultrarara vi-ii-V-I, única iii-vi-ii-V-I (nunca muda o volume, só a progressão)
  const I = [50, 54, 57, 61, 64], ii = [52, 55, 59, 62, 66], V = [45, 55, 59, 62, 66], vi = [47, 50, 54, 57, 61];
  const Vsus = [45, 55, 59, 62, 66], V7 = [45, 55, 61, 66];
  // final das maiores: D6/9 com baixo grave, sem o Dó# (ele roçava no Ré da melodia)
  const I69 = [38, 50, 54, 57, 59, 64];
  const bVIlid = [46, 58, 62, 64, 69], IVlid = [43, 55, 59, 61, 66]; // Sibmaj7(#11) e Solmaj7(#11): as "duas nuvens" da única
  // a melodia só sobe; quanto maior a raridade, mais "em casa" é a nota final: comum pousa na 9ª (no ar), incomum na 3ª (doce), rara na 5ª (estável), ultrarara na tônica pela sensível
  const PROG = {
    comum: { acordes: [[I, 0]], melodia: [[69, 0.05, 0.2], [76, 0.28, 1]] },
    incomum: { acordes: [[ii, 0.4], [I, 0]], melodia: [[69, 0.05, 0.17], [73, 0.22, 0.2], [78, 0.44, 1.1]] },
    rara: { acordes: [[ii, 0.36], [V, 0.36], [I, 0]], melodia: [[66, 0.05, 0.16], [69, 0.22, 0.16], [73, 0.4, 0.3], [81, 0.74, 1.2]] },
    ultrarara: { acordes: [[vi, 0.34], [ii, 0.34], [Vsus, 0.3], [V7, 0.36], [I69, 0]], cintila: true,
      melodia: [[76, 0.05, 0.16], [78, 0.22, 0.16], [81, 0.4, 0.3], [85, 0.98, 0.36], [86, 1.34, 1.6]] },
  };
  // única: o final "duas nuvens" (escolhido em 2026-12-02 entre 14 versões): ii -> V -> Sibmaj7(#11) -> Solmaj7(#11) -> I6/9, pouso no Fá# agudo (o sino alto faz o Ré)
  const FINAL_UNICA = { acordes: [[ii, 0.34], [V, 0.4], [bVIlid, 0.75], [IVlid, 0.75], [I69, 0]], cintila: true, sinoAlto: true,
    melodia: [[69, 0.05, 0.16], [73, 0.24, 0.24], [76, 0.52, 0.3], [77, 0.86, 0.5], [79, 1.5, 0.3], [81, 1.78, 0.22], [86, 2.0, 0.24], [90, 2.24, 2.6]] }; // o Fá# final cai junto com o D6/9

  const esticar = (p, k) => ({ ...p, acordes: p.acordes.map(([a, d]) => [a, d * k]), melodia: p.melodia.map(([m, t, d]) => [m, t * k, d * k]) });
  // tempo, desde o início da música, até ela resolver (último acorde + última nota da melodia)
  const resolucaoDe = (P) => 0.05 + Math.max(P.acordes.slice(0, -1).reduce((s, [, d]) => s + d, 0), P.melodia ? P.melodia.at(-1)[1] : 0);

  /* A frente da insígnia aparece num momento que o motor sabe (MotorInsignia.momentoDaFrente). Os acordes da música acompanham a abertura: a única é esticada
     (cerca de 1,25 vez) para a progressão inteira preencher o aro, os três pulsos e o selo, e o Fá# final e o D6/9 caírem exatamente no flash. */
  function progressao(r) {
    if (r !== "unica") return PROG[r] || PROG.comum;
    const k = (global.MotorInsignia.momentoDaFrente("unica") + GIRO - 0.05) / resolucaoDe(FINAL_UNICA);
    return esticar(FINAL_UNICA, k);
  }

  // protege cada chamada: um navegador sem áudio (ou um erro de síntese) deixa a revelação muda, nunca quebrada
  const seguro = (fn) => function () { try { return fn.apply(null, arguments); } catch (_) { return undefined; } };

  /* Antecipação (clique -> virada, 1,4 s): "brilho que acende, aberto" (escolhido em 2026-12-02): senos agudos levemente desafinados que cintilam e crescem, com um acorde
     Lá sus2 (Lá, Si, Mi, Si agudo) por baixo que começa abafado e vai clareando (filtro abrindo). Fica no Lá, o V de Ré: a revelação soa como a tensão resolvendo.
     Igual para todas as raridades, para não entregar a raridade. */
  function comecarAntecipacao() {
    ctx();
    const t = ac.currentTime, SUBIDA = 1.6;
    const g = ac.createGain(); g.gain.setValueAtTime(0, t); g.connect(mestre); g.connect(eco);
    const vivos = [];
    const seno = (m, vol, p) => {
      const o = ac.createOscillator(), og = ac.createGain(), pn = ac.createStereoPanner();
      o.frequency.value = hz(m); og.gain.value = vol; pn.pan.value = p || 0; o.connect(og).connect(pn).connect(g); o.start(t); vivos.push(o); return o;
    };
    g.gain.linearRampToValueAtTime(0.045, t + SUBIDA);
    [[93, -6, -0.4], [93, 7, 0.4], [88, 0, 0]].forEach(([m, d, p]) => { seno(m, 0.33, p).detune.value = d; });
    const acorde = [69, 71, 76, 83], cg = ac.createGain(), lp = ac.createBiquadFilter();
    lp.frequency.setValueAtTime(600, t); lp.frequency.exponentialRampToValueAtTime(4000, t + SUBIDA); // o acorde clareia
    cg.gain.setValueAtTime(0, t); cg.gain.linearRampToValueAtTime(0.18, t + SUBIDA); cg.connect(lp).connect(g);
    acorde.forEach((m, i) => {
      const o = ac.createOscillator(), pn = ac.createStereoPanner(); o.frequency.value = hz(m);
      pn.pan.value = (i - (acorde.length - 1) / 2) * 0.3; o.connect(pn).connect(cg); o.start(t); vivos.push(o);
    });
    antecipacao = { g, vivos };
  }

  function pararAntecipacao() {
    if (!antecipacao) return;
    const t = ac.currentTime, a = antecipacao; antecipacao = null;
    a.g.gain.cancelScheduledValues(t); a.g.gain.setTargetAtTime(0, t, 0.06);
    a.vivos.forEach((o) => { try { o.stop(t + 0.4); } catch (_) { /* já parou */ } });
  }

  // "fwip" de papel, igual para todas as raridades
  function virar() {
    ctx();
    const n = ruido(0.25), bp = ac.createBiquadFilter(), g = ac.createGain(), t = ac.currentTime;
    bp.type = "bandpass"; bp.Q.value = 1.2; bp.frequency.setValueAtTime(900, t); bp.frequency.exponentialRampToValueAtTime(3500, t + 0.18);
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.3, t + 0.03); g.gain.exponentialRampToValueAtTime(0.0001, t + 0.22);
    n.connect(bp).connect(g).connect(mestre); n.start(t);
  }

  /* Sincronia (14.5): a música é agendada para RESOLVER exatamente quando a frente aparece. Progressão mais longa que o caminho até lá: ela começa ainda no verso, que espera
     no brilho máximo (espera > 0). Mais curta: ela começa já dentro da abertura (inicio > 0). Devolve segundos desde agora. */
  function planejar(r) {
    const res = resolucaoDe(progressao(r)), frente = global.MotorInsignia.momentoDaFrente(r);
    const espera = Math.max(0, res - GIRO - frente);
    return { espera, inicio: espera + GIRO + frente - res };
  }

  // R&B: acordes de 9ª num "rhodes" de seno, dedilhado leve; a progressão cresce com a raridade, o volume não
  function revelar(r, atraso) {
    ctx();
    const t = ac.currentTime + 0.05 + Math.max(0, atraso || 0), P = progressao(r);
    let dt = 0;
    P.acordes.forEach(([notas, dur], k) => {
      const ult = k === P.acordes.length - 1;
      notas.forEach((m, i) => rhodes(hz(m), t + dt + i * 0.028, ult ? 3.2 : dur + 0.5, 0.11));
      dt += dur;
    });
    lead(P.melodia, t);
    // celesta uma oitava acima dobrando a melodia: o agudo que complementa o seno
    P.melodia.forEach(([m, d], i) => sino(hz(m + 12), t + d + 0.01, i === P.melodia.length - 1 ? 0.05 : 0.035));
    const [mf, df, durf] = P.melodia.at(-1); // brilhinho final, 5ª acima
    sino(hz(mf + 19), t + df + durf * 0.45, 0.022);
    if (P.cintila) [81, 83, 86, 88, 90].forEach((m, i) => sino(hz(m), t + df + 0.18 + i * 0.09, 0.018)); // nas maiores, a celesta abre o D6/9 em cascata depois do pouso
    if (P.sinoAlto) sino(hz(98), t + df + 0.75, 0.02);
  }

  /* Só na única: ambiente etéreo bem baixo enquanto a insígnia está na tela, "nuvens passando" (escolhido em 2026-12-02): continua o final com os mesmos acordes em seno
     (D6/9 -> Sib#11 -> D6/9 -> Sol#11, 8 s cada, cruzando devagar, abertos no estéreo), com um filtro que respira e brilhos esparsos de celesta (Ré pentatônica). */
  function ambiente(atraso) {
    if (amb) return;
    ctx();
    const t0 = ac.currentTime + (atraso == null ? 4 : atraso);
    const g = ac.createGain(); g.gain.setValueAtTime(0, t0); g.gain.linearRampToValueAtTime(1, t0 + 4);
    const lp = ac.createBiquadFilter(); lp.frequency.value = 1500; lp.Q.value = 0.3;
    const sweep = ac.createOscillator(), sg = ac.createGain(); sweep.frequency.value = 0.04; sg.gain.value = 500; // o filtro abre e fecha devagar
    sweep.connect(sg).connect(lp.frequency); sweep.start(t0);
    g.connect(lp).connect(mestre); lp.connect(eco);
    const vivos = [sweep], timers = [];
    const nuvem = (notas, t, dur, vol) => notas.forEach((m, i) => { // acorde de seno com ataque e saída lentos
      const o = ac.createOscillator(), og = ac.createGain(), p = ac.createStereoPanner();
      o.frequency.value = hz(m); o.detune.value = (i % 2 ? 1 : -1) * (3 + i);
      p.pan.value = ((i / (notas.length - 1)) - 0.5) * 0.7;
      og.gain.setValueAtTime(0, t); og.gain.linearRampToValueAtTime(vol, t + dur * 0.4); og.gain.linearRampToValueAtTime(0, t + dur);
      o.connect(og).connect(p).connect(g); o.start(t); o.stop(t + dur + 0.1); vivos.push(o);
    });
    const D69 = [50, 57, 59, 64, 66, 69], Sib = [46, 58, 62, 64, 69], Sol = [43, 55, 59, 61, 66];
    const PENTA = [74, 76, 78, 81, 83, 86, 88, 90]; // Ré pentatônica: sempre consonante com o D6/9
    const brilho = (vol) => sino(hz(PENTA[Math.floor(Math.random() * PENTA.length)]), ac.currentTime + 0.02, vol);
    const seq = [D69, Sib, D69, Sol], d = 8; let k = 0;
    const laco = () => { nuvem(seq[k % 4], t0 + k * d * 0.8, d + 2, 0.028); k++; timers.push(setTimeout(laco, d * 800)); };
    laco();
    const espalhar = () => { try { brilho(0.011); } catch (_) { /* áudio fechado */ } timers.push(setTimeout(espalhar, (4 + Math.random() * 4) * 1000)); };
    timers.push(setTimeout(espalhar, ((atraso == null ? 4 : atraso) + 4) * 1000));
    amb = { g, vivos, timers };
  }

  function pararAmbiente() {
    if (!amb) return;
    const t = ac.currentTime, a = amb; amb = null;
    a.timers.forEach(clearTimeout);
    a.g.gain.cancelScheduledValues(t); a.g.gain.setValueAtTime(a.g.gain.value, t); a.g.gain.linearRampToValueAtTime(0, t + 1.2);
    a.vivos.forEach((o) => { try { o.stop(t + 1.4); } catch (_) { /* já parou */ } });
  }

  // a janela vai fechar (ou a pessoa passou para a grade): corta tudo, inclusive a música da revelação já agendada
  function parar() {
    try { pararAntecipacao(); pararAmbiente(); } catch (_) { /* nada a parar */ }
    if (ac) { const velho = ac; ac = mestre = eco = null; try { velho.close(); } catch (_) { /* já fechado */ } }
  }

  global.SomRevelacao = {
    GIRO,
    aquecer: seguro(() => { ctx(); }), // cria o contexto (e o mixer) fora da hora do clique; sem gesto ele nasce suspenso e o clique o retoma
    comecarAntecipacao: seguro(comecarAntecipacao), pararAntecipacao: seguro(pararAntecipacao),
    virar: seguro(virar), revelar: seguro(revelar), ambiente: seguro(ambiente), pararAmbiente: seguro(pararAmbiente), parar,
    planejar: seguro(planejar), resolucao: seguro((r) => resolucaoDe(progressao(r))),
  };
})(window);

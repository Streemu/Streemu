// Testes da barra lateral (F8a) sem navegador: a ordem da lista de amigos, a contagem do Offline, a etiqueta Nv, o ponto da engrenagem (o vermelho tem prioridade), a lembrança do recolhido e o campo `aoVivo`
// do motor falso. O desenho com DOM é conferido no navegador (`?tela=casca`). Rodam com `npm test`.
import assert from "node:assert/strict";
import test from "node:test";
import {
  ITENS, acoesDoCartao, botaoDoLink, descricaoDoProprio, cabecalhoDeAmigos, devePiscarOSelo, deveFecharOCartao, naLive, quantasInsigniasNovas, intencaoDoChip, detalheDaTransmissao, estadoPadraoDaBarra, itensVisiveis, mesmoEstado, rotuloDosAvisos, agruparAmigos, descricaoDoAmigo, gravarRecolhida, lembrancaEmMemoria, lerHover, lerRecolhida, percentualDeXp, pontoDaEngrenagem, rotuloDaEngrenagem, rotuloNv, tituloDoOffline,
} from "../src/barra-modelo";
import { criarBarraFalsa } from "../src/barra-falsa";
import type { PessoaDoPerfil } from "../src/contrato";
import { criarPerfilFalso } from "../src/perfil-falso";
import { cliqueFechaOCartao, destinoDaAncora, lugarDoCartao } from "../src/perfil-modelo";

const pessoa = (parte: Partial<PessoaDoPerfil>): PessoaDoPerfil => ({ id: "c-aaaaaaaaaaaa", apelido: "Mimi", avatar: null, insignia: null, cor: null, nivel: null, nivelConta: null, online: true, eu: false, ...parte });

test("os itens possíveis: Transmitir em destaque (42), Início, Assistindo, Cinema, Arquivos e Insígnias (36); Grupos não é mais item", () => {
  assert.deepEqual(ITENS.map((i) => i.rotulo), ["Transmitir", "Início", "Assistindo", "Cinema", "Arquivos", "Insígnias"]);
  assert.deepEqual(ITENS.map((i) => i.altura), [42, 36, 36, 36, 36, 36]);
});

test("sem live e sem nada no palco: Transmitir, Início, Cinema, Arquivos e Insígnias (o item Assistindo só existe com live aberta)", () => {
  assert.deepEqual(itensVisiveis(estadoPadraoDaBarra()).map((i) => i.rotulo), ["Transmitir", "Início", "Cinema", "Arquivos", "Insígnias"]);
});

test("com a própria live o item vira 'Sua transmissão'; com N lives no palco aparece 'Assistindo (N)'", () => {
  const e = { ...estadoPadraoDaBarra(), suaTransmissao: { jogo: "Jogo de teste", espectadores: 2, minhaLiveAberta: false }, assistindo: 3 };
  const rotulos = itensVisiveis(e).map((i) => i.rotulo);
  assert.equal(rotulos[0], "Sua transmissão");
  assert.ok(rotulos.includes("Assistindo (3)"));
  assert.equal(detalheDaTransmissao(e.suaTransmissao), "Jogo de teste · 2 assistindo");
  assert.equal(detalheDaTransmissao({ jogo: "", espectadores: 0, minhaLiveAberta: false }), "ninguém assistindo");
  assert.equal(detalheDaTransmissao({ jogo: "X", espectadores: 1, minhaLiveAberta: true }), "X · 1 assistindo");
});

test("Cinema, Arquivos e Insígnias só aparecem quando o app os liga; os selos (pendentes, NOVO) vêm junto", () => {
  const e = { ...estadoPadraoDaBarra(), itens: { cinema: false, arquivos: true, mumu: true, grupos: true }, selos: { arquivos: 4, mumu: true, insignias: 0 } };
  const itens = itensVisiveis(e);
  assert.deepEqual(itens.map((i) => i.id), ["transmitir", "inicio", "arquivos", "mumu"]);
  assert.equal(itens.find((i) => i.id === "arquivos")?.selo, "4");
  assert.equal(itens.find((i) => i.id === "mumu")?.selo, "NOVO");
  assert.equal(itensVisiveis({ ...e, selos: { arquivos: 250, mumu: false, insignias: 0 } }).find((i) => i.id === "arquivos")?.selo, "99");
  assert.equal(itensVisiveis({ ...estadoPadraoDaBarra(), rotuloCinema: "Cinema · em exibição" }).find((i) => i.id === "cinema")?.rotulo, "Cinema · em exibição");
});

test("insígnia nova: o número (até 9+) toma o lugar do NOVO da Mumu e o nome acessível diz quantas; sem nova o NOVO volta (spec 054)", () => {
  const base = { ...estadoPadraoDaBarra(), selos: { arquivos: 0, mumu: true, insignias: 0 } };
  const mumu = (insignias: number) => itensVisiveis({ ...base, selos: { ...base.selos, insignias } }).find((i) => i.id === "mumu")!;
  assert.equal(mumu(0).selo, "NOVO");
  assert.equal(mumu(0).nomeAcessivel, "Insígnias, novidade");
  assert.deepEqual([1, 3, 9, 10, 40].map((n) => mumu(n).selo), ["1", "3", "9", "9+", "9+"]);
  assert.equal(mumu(1).nomeAcessivel, "Insígnias, 1 nova");
  assert.equal(mumu(12).nomeAcessivel, "Insígnias, 12 novas");
  assert.equal(itensVisiveis({ ...base, selos: { arquivos: 0, mumu: false, insignias: 2 } }).find((i) => i.id === "mumu")?.selo, "2", "o número vale mesmo sem o recado da Mumu");
  assert.equal(itensVisiveis({ ...base, selos: { arquivos: 0, mumu: false, insignias: 0 } }).find((i) => i.id === "mumu")?.selo, null);
  // app mais velho, sem o campo novo: vale zero
  const velho = { ...base, selos: { arquivos: 0, mumu: true } } as unknown as typeof base;
  assert.equal(quantasInsigniasNovas(velho), 0);
  assert.equal(itensVisiveis(velho).find((i) => i.id === "mumu")?.selo, "NOVO");
});

test("o selo pisca uma vez quando aparece ou cresce, só fora da live (spec 054, decisão 1)", () => {
  const vazio = estadoPadraoDaBarra();
  const com = (n: number, resto: Partial<typeof vazio> = {}) => ({ ...vazio, ...resto, selos: { ...vazio.selos, insignias: n } });
  assert.equal(devePiscarOSelo(vazio, com(1)), true, "apareceu");
  assert.equal(devePiscarOSelo(com(1), com(3)), true, "cresceu");
  assert.equal(devePiscarOSelo(com(3), com(3)), false, "igual");
  assert.equal(devePiscarOSelo(com(3), com(1)), false, "diminuiu (virou uma)");
  assert.equal(devePiscarOSelo(com(1), vazio), false, "sumiu");
  assert.equal(devePiscarOSelo(vazio, com(1, { suaTransmissao: { jogo: "J", espectadores: 0, minhaLiveAberta: false } })), false, "transmitindo: sem animação de entrada");
  assert.equal(devePiscarOSelo(vazio, com(2, { assistindo: 1 })), false, "assistindo: idem");
  assert.equal(naLive(vazio), false);
});

test("o NOVO também pisca uma vez ao aparecer, fora da live", () => {
  const vazio = estadoPadraoDaBarra();
  const novo = { ...vazio, selos: { ...vazio.selos, mumu: true } };
  assert.equal(devePiscarOSelo(vazio, novo), true);
  assert.equal(devePiscarOSelo(novo, novo), false, "igual");
  assert.equal(devePiscarOSelo(novo, vazio), false, "sumiu");
  assert.equal(devePiscarOSelo(vazio, { ...novo, assistindo: 1 }), false, "na live");
  assert.equal(devePiscarOSelo({ ...vazio, selos: { ...vazio.selos, insignias: 2 } }, novo), false, "o número deu lugar ao NOVO: o selo não apareceu agora");
});

test("o rodapé é um botão só: o nome acessível diz nível, XP, insígnia e novas, e pula o que não há", () => {
  assert.equal(descricaoDoProprio({ apelido: "Mimi", nivelConta: 12, xp: "40 de 100 XP", insignia: "Mumu Pipoca", novas: 2 }), "Abrir o seu cartão, Mimi, Nv 12, 40 de 100 XP, insígnia em uso: Mumu Pipoca, Insígnias, 2 novas");
  assert.equal(descricaoDoProprio({ apelido: "Mimi", nivelConta: null, xp: null, insignia: null, novas: 0 }), "Abrir o seu cartão, Mimi");
});

test("?barra=novidade mostra o NOVO no item Insígnias", async () => {
  const e = await criarBarraFalsa("novidade").barraObter();
  assert.equal(itensVisiveis(e).find((i) => i.id === "mumu")?.selo, "NOVO");
});

test("a barra falsa e o perfil falso levam ?novas=N: selo e pontinho pela barra, as cartas pelo perfil", async () => {
  assert.equal((await criarBarraFalsa(null, "3").barraObter()).selos.insignias, 3);
  assert.equal((await criarBarraFalsa("ao-vivo", "2").barraObter()).selos.insignias, 2, "combina com a live");
  assert.equal((await criarBarraFalsa("ao-vivo").barraObter()).selos.insignias, 0);
  assert.equal((await criarBarraFalsa(null, "abc").barraObter()).selos.insignias, 0, "texto vale zero");
  assert.equal((await criarBarraFalsa(null, "500").barraObter()).selos.insignias, 99, "teto");
});

test("o cabeçalho de Amigos leva o grupo escolhido; o texto do aviso só aparece silenciado", () => {
  assert.equal(cabecalhoDeAmigos(null), "Amigos");
  assert.equal(cabecalhoDeAmigos("Todos os grupos"), "Amigos · Todos os grupos");
  assert.equal(rotuloDosAvisos({ silenciado: false, texto: "Notificações", atividadeNova: false }), "Avisos");
  assert.equal(rotuloDosAvisos({ silenciado: true, texto: "Silenciadas até 15:30", atividadeNova: false }), "Silenciadas até 15:30");
});

test("os botões do cartão: convidar e enviar arquivo só para amigo online; convidar some com a live pública", () => {
  const base = estadoPadraoDaBarra();
  assert.deepEqual(acoesDoCartao(base, { online: true, eu: false }).map((a) => a.id), ["convidar", "enviar"]);
  assert.equal(acoesDoCartao(base, { online: true, eu: false })[0]?.rotulo, "Convidar para uma transmissão privada");
  assert.equal(acoesDoCartao({ ...base, convite: "enviar" }, { online: true, eu: false })[0]?.rotulo, "Convidar");
  assert.deepEqual(acoesDoCartao({ ...base, convite: null }, { online: true, eu: false }).map((a) => a.id), ["enviar"]);
  assert.deepEqual(acoesDoCartao({ ...base, itens: { ...base.itens, arquivos: false } }, { online: true, eu: false }).map((a) => a.id), ["convidar"]);
  assert.deepEqual(acoesDoCartao(base, { online: false, eu: false }), []);
  assert.deepEqual(acoesDoCartao(base, { online: true, eu: true }), []);
});

test("o estado igual não redesenha; a barra falsa avisa quando muda e registra os pedidos", async () => {
  const a = estadoPadraoDaBarra();
  assert.equal(mesmoEstado(a, { ...a }), true);
  assert.equal(mesmoEstado(a, { ...a, assistindo: 1 }), false);
  const barra = criarBarraFalsa();
  const vistos: boolean[] = [];
  barra.aoMudarBarra((e) => vistos.push(e.recolhida));
  await barra.barraRecolher(true);
  await barra.barraIr("minhaLive");
  assert.deepEqual(vistos, [true]);
  assert.deepEqual(barra.chamadas, ["recolher:true", "ir:minhaLive"]);
  const vivo = await criarBarraFalsa("ao-vivo").barraObter();
  assert.ok(vivo.suaTransmissao !== null && vivo.atualizacao && vivo.assistindo > 0);
  assert.equal(mesmoEstado(vivo, { ...vivo, suaTransmissao: { ...vivo.suaTransmissao!, linkDaLive: false } }), false, "o link deixou de valer: a barra se redesenha");
});

test("o rótulo e o ícone do botão do link: copiou, não copiou e nada a dizer", () => {
  const t = { jogo: "J", espectadores: 0, minhaLiveAberta: false, linkDaLive: true };
  assert.deepEqual(botaoDoLink(t), { rotulo: "Copiar link da live", icone: "link" });
  assert.deepEqual(botaoDoLink({ ...t, linkCopiado: true }), { rotulo: "Link copiado", icone: "ok" });
  assert.deepEqual(botaoDoLink({ ...t, linkCopiado: false }), { rotulo: "O link não foi copiado", icone: "aviso" });
  assert.deepEqual(botaoDoLink({ ...t, linkCopiado: null }), { rotulo: "Copiar link da live", icone: "link" });
});

test("a lista de amigos: ao vivo primeiro, depois online, depois offline, cada grupo por nome; a própria pessoa não entra", () => {
  const g = agruparAmigos([
    pessoa({ id: "c-1", apelido: "Zeca", online: true }),
    pessoa({ id: "c-2", apelido: "Ana", online: true, aoVivo: true }),
    pessoa({ id: "c-3", apelido: "Bia", online: false }),
    pessoa({ id: "c-4", apelido: "Caio", online: true }),
    pessoa({ id: "c-5", apelido: "Duda", online: false }),
    pessoa({ id: "c-6", apelido: "Eu", online: true, eu: true }),
    pessoa({ id: "c-7", apelido: "Beto", online: true, aoVivo: true }),
  ]);
  assert.deepEqual(g.aoVivo.map((p) => p.apelido), ["Ana", "Beto"]);
  assert.deepEqual(g.online.map((p) => p.apelido), ["Caio", "Zeca"]);
  assert.deepEqual(g.offline.map((p) => p.apelido), ["Bia", "Duda"]);
});

test("aoVivo ausente vale falso, e quem está ao vivo conta como online mesmo que o app diga offline", () => {
  const g = agruparAmigos([pessoa({ id: "c-1", apelido: "Lia", online: false, aoVivo: true }), pessoa({ id: "c-2", apelido: "Teo", online: false })]);
  assert.deepEqual(g.aoVivo.map((p) => p.apelido), ["Lia"]);
  assert.deepEqual(g.offline.map((p) => p.apelido), ["Teo"]);
});

test("o título do grupo recolhido conta só os offline: 'Offline — N'", () => {
  const g = agruparAmigos([pessoa({ id: "c-1", online: false }), pessoa({ id: "c-2", apelido: "Teo", online: false }), pessoa({ id: "c-3", apelido: "Lia" })]);
  assert.equal(tituloDoOffline(g.offline.length), "Offline — 2");
  assert.equal(tituloDoOffline(0), "Offline — 0");
});

test("a etiqueta é 'Nv N' do nível da conta; sem nível (nulo, 0, negativo), nenhuma", () => {
  assert.equal(rotuloNv(11), "Nv 11");
  assert.equal(rotuloNv(1), "Nv 1");
  assert.equal(rotuloNv(null), null);
  assert.equal(rotuloNv(0), null);
  assert.equal(rotuloNv(-3), null);
  assert.equal(rotuloNv(Number.NaN), null);
});

test("a frase da linha do amigo diz o estado e o Nv", () => {
  assert.equal(descricaoDoAmigo(pessoa({ apelido: "Lia", nivelConta: 11, aoVivo: true })), "Lia, ao vivo, Nv 11. Abrir o cartão.");
  assert.equal(descricaoDoAmigo(pessoa({ apelido: "Teo", nivelConta: null })), "Teo, online. Abrir o cartão.");
  assert.equal(descricaoDoAmigo(pessoa({ apelido: "Caio", online: false, nivelConta: 2 })), "Caio, offline, Nv 2. Abrir o cartão.");
});

test("o ponto da engrenagem: vermelho (falha) vence o roxo (novidade); tudo certo, nenhum", () => {
  assert.equal(pontoDaEngrenagem(true, 5), "falha");
  assert.equal(pontoDaEngrenagem(true, 0), "falha");
  assert.equal(pontoDaEngrenagem(false, 2), "novidade");
  assert.equal(pontoDaEngrenagem(false, 0), null);
  assert.ok(/falha no Diagnóstico/.test(rotuloDaEngrenagem("falha")));
  assert.ok(/novidade/.test(rotuloDaEngrenagem("novidade")));
  assert.equal(rotuloDaEngrenagem(null), "Configurações");
});

test("a barra de XP do rodapé fica entre 0 e 100", () => {
  assert.equal(percentualDeXp(0.42), 42);
  assert.equal(percentualDeXp(-1), 0);
  assert.equal(percentualDeXp(7), 100);
  assert.equal(percentualDeXp(Number.NaN), 0);
});

test("a barra lembra se está recolhida (aberta de saída) e o hover vem ligado", () => {
  const l = lembrancaEmMemoria();
  assert.equal(lerRecolhida(l), false);
  assert.equal(lerHover(l), true);
  gravarRecolhida(l, true);
  assert.equal(lerRecolhida(l), true);
  gravarRecolhida(l, false);
  assert.equal(lerRecolhida(l), false);
  assert.equal(lerHover(lembrancaEmMemoria({ "streemu.barra.hover": "0" })), false);
});

test("o motor falso deixa 2 amigos ao vivo e o resto sem o campo", async () => {
  const membros = await criarPerfilFalso().salaMembros();
  const g = agruparAmigos(membros);
  assert.equal(g.aoVivo.length, 2);
  assert.ok(g.aoVivo.every((p) => p.online));
  assert.ok(g.offline.length >= 1);
  assert.ok(membros.filter((p) => p.aoVivo === undefined).length >= 3);
});

test("o motor falso manda nome e arte da insígnia de quem tem uma; quem não tem fica sem o campo", async () => {
  const membros = await criarPerfilFalso().salaMembros();
  const lia = membros.find((p) => p.apelido === "Lia");
  const nina = membros.find((p) => p.apelido === "Nina");
  assert.ok(lia !== undefined && lia.insigniaNome !== undefined && lia.insigniaNome !== "" && typeof lia.insigniaArte === "string" && lia.insigniaArte.startsWith("data:"));
  assert.ok(nina !== undefined && nina.insignia === null && nina.insigniaNome === undefined);
  assert.ok(new Set(membros.filter((p) => !p.eu && p.nivel !== null).map((p) => p.nivel)).size >= 3, "níveis de moldura variados para a prova");
});

test("a descrição da linha cita a insígnia só quando há nome (o selo é aria-hidden e a dica é só o nome)", () => {
  assert.equal(descricaoDoAmigo(pessoa({ insignia: "mumu-shiny", insigniaNome: "Mumu Shiny", insigniaArte: "data:image/png;base64,AAAA" })), "Mimi, online, insígnia Mumu Shiny. Abrir o cartão.");
  assert.equal(descricaoDoAmigo(pessoa({})), "Mimi, online. Abrir o cartão.");
});

// ---------------------------------------------------------------- o cartão ao lado da linha (047 §5)

const linha = { left: 8, right: 224, top: 200, bottom: 244 };

test("o cartão nasce ao lado da linha: x = borda direita + 8, na altura dela", () => {
  assert.deepEqual(lugarDoCartao(linha, 360, 300, 1280, 760), { x: 232, y: 200 });
});

test("sobe se não couber embaixo, e nunca sai da janela", () => {
  assert.deepEqual(lugarDoCartao({ ...linha, top: 600, bottom: 644 }, 360, 300, 1280, 760), { x: 232, y: 452 });
  assert.equal(lugarDoCartao({ ...linha, top: -50, bottom: -6 }, 360, 300, 1280, 760).y, 8);
});

test("sem lugar à direita vai à esquerda; sem lugar dos dois lados cai por cima, abaixo da linha (ou acima)", () => {
  assert.deepEqual(lugarDoCartao({ left: 900, right: 1100, top: 100, bottom: 144 }, 360, 300, 1280, 760), { x: 532, y: 100 });
  assert.deepEqual(lugarDoCartao(linha, 360, 300, 500, 760), { x: 8, y: 252 });
  assert.deepEqual(lugarDoCartao({ ...linha, top: 500, bottom: 544 }, 360, 300, 500, 760), { x: 8, y: 192 });
});

test("o clique fora fecha o cartão; na própria âncora ou dentro dele, não", () => {
  assert.equal(cliqueFechaOCartao(false, false), true);
  assert.equal(cliqueFechaOCartao(false, true), false);
  assert.equal(cliqueFechaOCartao(true, false), false);
});

test("sem âncora nova depois do redesenho o cartão fecha", () => {
  assert.equal(destinoDaAncora(true), "trocar");
  assert.equal(destinoDaAncora(false), "fechar");
});

test("o chip da lista pede abrir quando diz Assistir e fechar quando diz Assistindo (o app ignora o que não bate com o estado dele)", async () => {
  assert.equal(intencaoDoChip(pessoa({ assistindo: false })), true);
  assert.equal(intencaoDoChip(pessoa({})), true);
  assert.equal(intencaoDoChip(pessoa({ assistindo: true })), false);
  const barra = criarBarraFalsa();
  await barra.salaAssistir("c-aaaaaaaaaaaa", intencaoDoChip(pessoa({ assistindo: false })));
  await barra.salaAssistir("c-aaaaaaaaaaaa", intencaoDoChip(pessoa({ assistindo: true })));
  assert.deepEqual(barra.chamadas, ["assistir:c-aaaaaaaaaaaa:abrir", "assistir:c-aaaaaaaaaaaa:fechar"]);
});

test("o cartão fecha quando o hover cai OU quando o app tira o espaço do cartão (com a barra aberta de vez só o segundo acontece)", () => {
  const base = estadoPadraoDaBarra();
  const comCartao = { ...base, hover: true, cartao: true };
  assert.equal(deveFecharOCartao(comCartao, { ...comCartao, hover: false, cartao: false }), true);
  assert.equal(deveFecharOCartao({ ...base, cartao: true }, { ...base, cartao: false }), true, "barra aberta de vez: o hover não muda, o espaço some");
  assert.equal(deveFecharOCartao(comCartao, { ...comCartao, hover: false }), true, "a barra por cima fechou");
  assert.equal(deveFecharOCartao(comCartao, comCartao), false);
  assert.equal(deveFecharOCartao(base, { ...base, cartao: true }), false, "ganhar o espaço não fecha nada");
});

test("a barra falsa dá o espaço do cartão ao aceitar o hover e o tira ao devolvê-lo (o app de verdade faz o mesmo no estado)", async () => {
  const barra = criarBarraFalsa();
  const vistos: boolean[] = [];
  barra.aoMudarBarra((e) => vistos.push(e.cartao));
  assert.equal(await barra.barraHover(true), true);
  assert.equal(await barra.barraHover(false), true);
  assert.deepEqual(vistos, [true, false]);
});

test("o retângulo do cartão (barraHover com retangulo) só diz onde ele está: não muda o estado nem entra nas chamadas", async () => {
  const barra = criarBarraFalsa();
  const vistos: boolean[] = [];
  barra.aoMudarBarra((e) => vistos.push(e.cartao));
  assert.equal(await barra.barraHover(true), true);
  assert.equal(await barra.barraHover(true, { x: 221, y: 250, largura: 360, altura: 265 }), true);
  assert.equal(await barra.barraHover(true, { x: 221, y: 250, largura: 360, altura: 300 }), true, "o cartão cresceu (o fichário chegou)");
  assert.deepEqual(barra.retangulosDoCartao, [{ x: 221, y: 250, largura: 360, altura: 265 }, { x: 221, y: 250, largura: 360, altura: 300 }]);
  assert.deepEqual(barra.chamadas, ["hover:true"]);
  assert.deepEqual(vistos, [true], "só o primeiro pedido deu o espaço");
});

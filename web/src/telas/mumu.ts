// O cantinho da Mumu: a arte, os recados (o novo num balão), o feedback e onde nos encontrar.

import "./mumu.css";
import { com, el } from "../dom";
import { icone } from "../icones";
import { ErroDaPonte } from "../ponte";
import { botao, cartao, criarPagina, erroComTentar, esqueleto } from "./base";
import { contador, haEnvio, podeEnviar, rotuloDoEnvio, type EstadoDaMumu, type RecadoDaTela } from "./mumu-modelo";
import type { TelaWeb } from "./tipos";

const FRASE_DE_FALHA = "Não deu para fazer isso agora. Tente de novo.";
const frase = (e: unknown): string => (e instanceof ErroDaPonte ? e.frase : FRASE_DE_FALHA);

export const telaMumu: TelaWeb = {
  nome: "mumu",
  politica: "manter",
  criar({ motor }) {
    const modulo = motor.modulo<EstadoDaMumu>("mumu");
    const pagina = criarPagina({ titulo: "Cantinho da Mumu", icone: "insignias" });
    const tituloDaPagina = pagina.elemento.querySelector("h1");

    // a arte
    const imagem = com(el("img", "mumu-imagem"), { alt: "Mumu", decoding: "async" });
    imagem.hidden = true;
    const figura = el("figure", "mumu-arte", undefined, [imagem]);
    const artes = new Map<string, string>();
    let arteAtual = "";
    const pedirArte = (nome: string): void => {
      arteAtual = nome;
      figura.dataset["arte"] = nome === "quarto" ? "quarto" : "pose";
      const pronta = artes.get(nome);
      if (pronta !== undefined) { imagem.src = pronta; imagem.hidden = false; return; }
      void modulo.acao<{ url: string | null }>("arte", { nome }).then((r) => {
        if (r.url === null) return;
        artes.set(nome, r.url);
        if (arteAtual === nome) { imagem.src = r.url; imagem.hidden = false; }
      }).catch(() => { imagem.hidden = true; });
    };

    // os recados
    const recados = com(el("section", "mumu-recados"), { "aria-label": "Recados" });
    let recadosFeitos = "";
    const recado = (r: RecadoDaTela | null, texto: string, primeiro: boolean): HTMLElement => {
      const cabecalho = r === null ? [] : [el("header", "mumu-recado-topo", undefined, [
        ...(r.novo ? [el("span", "mumu-selo", "NOVO")] : []),
        ...(r.data === null ? [] : [com(el("time", "mumu-data", r.data), r.dataExtenso === null ? {} : { title: r.dataExtenso })]),
        el("strong", "", r.titulo),
      ])];
      return el("article", primeiro ? `mumu-balao${r?.novo ? " novo" : ""}` : "mumu-antigo", undefined, [...cabecalho, el("p", "mumu-recado-texto", texto)]);
    };

    // o feedback
    const explicacao = el("p", "mumu-explica");
    const caixa = com(el("textarea", "mumu-caixa"), { rows: "4", placeholder: "Escreva aqui...", "aria-label": "Sua mensagem para a equipe" });
    const contagem = el("span", "mumu-contador");
    const comNome = com(el("input", ""), { type: "checkbox" });
    const nomeRotulo = el("label", "mumu-com-nome", undefined, [comNome, el("span", "", "Mandar com meu nome")]);
    const enviar = botao("Enviar", () => { void mandar(); }, "primario");
    const resultado = com(el("p", "mumu-resultado"), { role: "status" });
    let daPagina = false, doApp = false, maximo = 1000;
    const atualizarBotao = (): void => {
      const enviando = haEnvio(daPagina, doApp);
      enviar.disabled = !podeEnviar({ texto: caixa.value, enviando });
      enviar.textContent = rotuloDoEnvio(enviando);
      caixa.readOnly = enviando;
      comNome.disabled = enviando;
      contagem.textContent = contador(caixa.value, maximo);
    };
    caixa.addEventListener("input", () => { resultado.textContent = ""; atualizarBotao(); });

    async function mandar(): Promise<void> {
      if (!podeEnviar({ texto: caixa.value, enviando: haEnvio(daPagina, doApp) })) return;
      daPagina = true;
      resultado.textContent = "";
      atualizarBotao();
      try {
        const r = await modulo.acao<{ ok: boolean; frase: string }>("feedback.enviar", { texto: caixa.value, comNome: comNome.checked });
        if (r.ok) { caixa.value = ""; comNome.checked = false; }
        resultado.className = r.ok ? "mumu-resultado ok" : "mumu-resultado erro";
        resultado.textContent = r.frase;
      } catch (e) {
        resultado.className = "mumu-resultado erro";
        resultado.textContent = frase(e);
      } finally {
        daPagina = false;
        atualizarBotao();
      }
    }

    const feedback = cartao([
      el("h2", "t-secao", "Dar feedback"), explicacao, caixa, el("div", "mumu-sob-caixa", undefined, [nomeRotulo, contagem]), el("div", "mumu-enviar", undefined, [enviar]), resultado,
    ], "mumu-feedback");

    // onde nos encontrar
    const redesTexto = el("p", "mumu-explica");
    const redesErro = com(el("p", "mumu-resultado erro"), { role: "alert" });
    const instagram = botao("Abrir o Instagram", () => {
      redesErro.textContent = "";
      void modulo.acao("instagram").catch((e) => { redesErro.textContent = frase(e); });
    });
    instagram.classList.add("com-icone");
    instagram.prepend(icone("linkExterno", 18));
    const redes = cartao([el("h2", "t-secao", "Onde nos encontrar"), redesTexto, el("div", "mumu-enviar", undefined, [instagram]), redesErro], "mumu-redes");

    const conteudo = el("div", "mumu-grade", undefined, [figura, recados, el("div", "mumu-lado", undefined, [feedback, redes])]);

    const desenhar = (estado: EstadoDaMumu): void => {
      if (conteudo.parentElement !== pagina.corpo) pagina.corpo.replaceChildren(conteudo);
      if (tituloDaPagina !== null && tituloDaPagina.textContent !== estado.titulo) tituloDaPagina.textContent = estado.titulo;
      if (estado.arte !== arteAtual) pedirArte(estado.arte);
      const chave = JSON.stringify(estado.recados) + estado.padrao;
      if (chave !== recadosFeitos) {
        recadosFeitos = chave;
        const [primeiro, ...antigos] = estado.recados;
        recados.replaceChildren(
          primeiro === undefined ? recado(null, estado.padrao, true) : recado(primeiro, primeiro.texto, true),
          ...antigos.map((r) => recado(r, r.texto, false)),
        );
      }
      explicacao.textContent = estado.textoFeedback;
      redesTexto.textContent = estado.textoRedes;
      maximo = estado.textoMax;
      caixa.maxLength = maximo;
      doApp = estado.enviando;
      atualizarBotao();
    };
    modulo.aoMudar(desenhar);
    atualizarBotao();

    const carregar = async (): Promise<void> => {
      const espera = modulo.estado === undefined ? setTimeout(() => pagina.corpo.replaceChildren(esqueleto(2)), 150) : null;
      try { await modulo.obter(); }
      catch (e) { pagina.corpo.replaceChildren(erroComTentar(e, () => { void carregar(); }, { telaInteira: true })); }
      finally { if (espera !== null) clearTimeout(espera); }
    };

    return { elemento: pagina.elemento, abrir: carregar };
  },
};

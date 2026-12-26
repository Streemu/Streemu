// Apoiar: um bilhete da Mumu e do Streemu. Só leva ao site; nada de valor nem pagamento no app.

import "./apoiar.css";
import { com, el } from "../dom";
import { icone } from "../icones";
import { ErroDaPonte } from "../ponte";
import { botao, criarPagina, erroComTentar, esqueleto } from "./base";
import type { TelaWeb } from "./tipos";

export interface EstadoDoApoiar {
  readonly recado: string;
  readonly assinatura: string;
  readonly botao: string;
  readonly copiar: string;
  readonly endereco: string;
  /** Só quando o navegador não abriu. */
  readonly aviso: string | null;
}

const frase = (e: unknown): string => (e instanceof ErroDaPonte ? e.frase : "Não deu para fazer isso agora. Tente de novo.");

export const telaApoiar: TelaWeb = {
  nome: "apoiar",
  politica: "manter",
  criar({ motor }) {
    const modulo = motor.modulo<EstadoDoApoiar>("apoiar");
    const pagina = criarPagina({ titulo: "Apoiar o Streemu", icone: "coracao" });

    const imagem = com(el("img", "apoiar-imagem"), { alt: "Mumu e o gato Streemu colocando moedas num pote", decoding: "async" });
    imagem.hidden = true;
    const artes = new Map<string, string>();
    let temaPedido = "";
    const pedirArte = (): void => {
      const tema = motor.tema() === "claro" ? "claro" : "escuro";
      if (tema === temaPedido) return;
      temaPedido = tema;
      const pronta = artes.get(tema);
      if (pronta !== undefined) { imagem.src = pronta; imagem.hidden = false; return; }
      void modulo.acao<{ url: string | null }>("arte", { tema }).then((r) => {
        if (r.url === null) return;
        artes.set(tema, r.url);
        if (temaPedido === tema) { imagem.src = r.url; imagem.hidden = false; }
      }).catch(() => { temaPedido = ""; imagem.hidden = true; });
    };

    const recado = el("p", "apoiar-recado");
    const assinatura = el("p", "apoiar-assinatura");
    const erro = com(el("p", "apoiar-erro"), { role: "alert" });
    const abrir = botao("", () => {
      erro.textContent = "";
      void modulo.acao("abrir").catch((e) => { erro.textContent = frase(e); });
    }, "primario");
    abrir.classList.add("com-icone");
    const rotuloAbrir = el("span", "");
    abrir.replaceChildren(icone("linkExterno", 18), rotuloAbrir);
    let avisoCopiado: ReturnType<typeof setTimeout> | null = null;
    let textoCopiar = "Copiar link";
    const copiar = botao(textoCopiar, () => {
      erro.textContent = "";
      void modulo.acao("copiar").then(() => {
        copiar.textContent = "Copiado";
        if (avisoCopiado !== null) clearTimeout(avisoCopiado);
        avisoCopiado = setTimeout(() => { copiar.textContent = textoCopiar; }, 2000);
      }).catch((e) => { erro.textContent = frase(e); });
    });
    const aviso = com(el("p", "apoiar-aviso"), { role: "status" });
    const falha = el("div", "apoiar-falha", undefined, [aviso, copiar]);
    const endereco = el("p", "apoiar-endereco");
    const bilhete = el("article", "apoiar-bilhete", undefined, [
      el("span", "apoiar-coracao", undefined, [icone("coracao", 24)]), recado, assinatura, el("div", "apoiar-acao", undefined, [abrir]), endereco, falha, erro,
    ]);
    const conteudo = el("div", "apoiar-grade", undefined, [el("figure", "apoiar-arte", undefined, [imagem]), bilhete]);

    const desenhar = (estado: EstadoDoApoiar): void => {
      if (conteudo.parentElement !== pagina.corpo) pagina.corpo.replaceChildren(conteudo);
      recado.textContent = estado.recado;
      assinatura.textContent = estado.assinatura;
      rotuloAbrir.textContent = estado.botao;
      abrir.title = `Abre ${estado.endereco} no navegador`;
      endereco.textContent = estado.endereco;
      textoCopiar = estado.copiar;
      if (avisoCopiado === null) copiar.textContent = textoCopiar;
      aviso.textContent = estado.aviso ?? "";
      falha.hidden = estado.aviso === null;
      pedirArte();
    };
    modulo.aoMudar(desenhar);
    motor.aoMudarTema(() => { if (temaPedido !== "") pedirArte(); });

    const carregar = async (): Promise<void> => {
      const espera = modulo.estado === undefined ? setTimeout(() => pagina.corpo.replaceChildren(esqueleto(2)), 150) : null;
      try { await modulo.obter(); }
      catch (e) { pagina.corpo.replaceChildren(erroComTentar(e, () => { void carregar(); }, { telaInteira: true })); }
      finally { if (espera !== null) clearTimeout(espera); }
    };

    return { elemento: pagina.elemento, abrir: carregar };
  },
};

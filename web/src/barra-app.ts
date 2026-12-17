// A página da barra lateral dentro do app (plano 048, F8b): a SEGUNDA WebView2 do app, que ocupa o lugar da barra de sempre. É o mesmo pacote da casca; o app marca o HTML com `data-tela="barra"` e só esta
// montagem roda (a barra e mais nada). O estado, a largura, o recolhido e o hover são do app: aqui só se desenha o que ele manda e se devolvem os cliques (`barra.*`, `sala.assistir`...). Qualquer
// recusa do app (ele mesmo já avisou a pessoa) é ignorada: a barra nunca vira janela de erro.

import { intencaoDoChip, lembrancaEmMemoria } from "./barra-modelo";
import { criarBarraLateral } from "./barra-tela";
import type { Motor } from "./contrato";
import { criarArmazemDoPerfil } from "./perfil-estado";

const semErro = (): void => undefined;

/** Dois quadros: o app só mostra a janelinha depois que a barra foi desenhada (sem piscar em branco no lugar da barra de sempre). Com a janela minimizada ou na bandeja o navegador não pinta quadro nenhum: o prazo evita esperar para sempre. */
const doisQuadros = (): Promise<void> => new Promise((fim) => {
  const prazo = setTimeout(fim, 400);
  requestAnimationFrame(() => requestAnimationFrame(() => { clearTimeout(prazo); fim(); }));
});

export async function montarBarraNoApp(raiz: HTMLElement, motor: Motor): Promise<void> {
  const b = motor.barra;
  if (b === undefined) throw new Error("O motor do app não tem a barra lateral.");
  const armazem = motor.perfil === undefined ? null : criarArmazemDoPerfil(motor.perfil);
  const barra = criarBarraLateral({
    motor, armazem, lembranca: lembrancaEmMemoria(), peloApp: true,
    aoIr: (destino, extra) => { void b.barraIr(destino, extra).catch(semErro); },
    // a intenção vai junto (abrir se a barra mostra "Assistir", fechar se mostra "Assistindo"): o app recusa o que não bate com o estado dele, e um segundo clique antes da barra atualizar não fecha a live recém-aberta
    aoAssistir: (p) => { void b.salaAssistir(p.id, intencaoDoChip(p)).catch(semErro); },
    aoVerFichario: (p) => { void b.barraIr("fichario", p.id === "" ? undefined : { id: p.id }).catch(semErro); }, // a tela do fichário da casca do app (a da própria pessoa ou a do amigo do cartão)
    aoAcaoDoCartao: (acao, p) => { void (acao === "convidar" ? b.salaConvidar(p.id) : b.arquivoEnviar(p.id)).catch(semErro); },
  });
  raiz.replaceChildren(barra.elemento);
  await barra.iniciar();
  if (armazem !== null) await Promise.race([armazem.recarregar(), new Promise<void>((fim) => setTimeout(fim, 1500))]); // a lista chega depois, por `perfil.mudou`, se a leitura demorar
  await doisQuadros();
  await b.barraPronta().catch(semErro);
}

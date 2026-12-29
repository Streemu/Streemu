// A página da barra lateral dentro do app (plano 048, F8b): a SEGUNDA WebView2 do app, que ocupa o lugar da barra de sempre. É o mesmo pacote da casca; o app marca o HTML com `data-tela="barra"` e só esta
// montagem roda (a barra e mais nada). O estado, a largura, o recolhido e o hover são do app: aqui só se desenha o que ele manda e se devolvem os cliques (`barra.*`, `sala.assistir`...). Qualquer
// recusa do app (ele mesmo já avisou a pessoa) é ignorada: a barra nunca vira janela de erro.

import { aguardarDoisQuadros, ambienteDoNavegador } from "./barra-quadros";
import { intencaoDoChip, lembrancaEmMemoria } from "./barra-modelo";
import { criarBarraLateral } from "./barra-tela";
import type { Motor } from "./contrato";
import { criarArmazemDoPerfil } from "./perfil-estado";

const semErro = (): void => undefined;

/** Dois quadros de verdade: o app só mostra a janelinha depois que a barra foi desenhada. Com a janela escondida (bandeja, entrada do Windows) o navegador não pinta: espera ficar visível (`barra-quadros.ts`); o prazo só vale com a página visível. */
const doisQuadros = (): Promise<void> => aguardarDoisQuadros(ambienteDoNavegador());

/** O logo (dos dois temas, para a troca não piscar) já decodificado antes de a janela aparecer: ele é um arquivo à parte, não vem no pacote. Sem arte ou lento, a barra aparece assim mesmo. */
const logoPronto = (): Promise<unknown> => Promise.race([
  Promise.all(["/arte/logo-barra.png", "/arte/logo-barra-claro.png"].map((src) => { const i = new Image(); i.src = src; return i.decode().catch(semErro); })),
  new Promise<void>((fim) => setTimeout(fim, 500)),
]);

export async function montarBarraNoApp(raiz: HTMLElement, motor: Motor): Promise<void> {
  const b = motor.barra;
  if (b === undefined) throw new Error("O motor do app não tem a barra lateral.");
  const armazem = motor.perfil === undefined ? null : criarArmazemDoPerfil(motor.perfil);
  const barra = criarBarraLateral({
    motor, armazem, lembranca: lembrancaEmMemoria(), peloApp: true,
    aoIr: (destino, extra) => { void b.barraIr(destino, extra).catch(semErro); },
    // a intenção vai junto (abrir se a barra mostra "Assistir", fechar se mostra "Assistindo"): o app recusa o que não bate com o estado dele, e um segundo clique antes da barra atualizar não fecha a live recém-aberta
    aoAssistir: (p) => { void b.salaAssistir(p.id, intencaoDoChip(p)).catch(semErro); },
    aoVerFichario: (p, atelie) => { void b.barraIr("fichario", atelie === "nome" ? { atelie } : p.id === "" ? undefined : { id: p.id }).catch(semErro); }, // a tela do fichário da casca do app (a da própria pessoa ou a do amigo do cartão)
    aoAcaoDoCartao: (acao, p) => { void (acao === "convidar" ? b.salaConvidar(p.id) : b.arquivoEnviar(p.id)).catch(semErro); },
  });
  const logo = logoPronto();
  raiz.replaceChildren(barra.elemento);
  await barra.iniciar();
  if (armazem !== null) await Promise.race([armazem.recarregar(), new Promise<void>((fim) => setTimeout(fim, 1500))]); // a lista chega depois, por `perfil.mudou`, se a leitura demorar
  await logo;
  await doisQuadros();
  await b.barraPronta().catch(semErro);
}

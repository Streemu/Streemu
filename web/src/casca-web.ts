// A casca com a barra lateral (plano 048, F8a): a barra à esquerda e a área de conteúdo à direita, só no navegador e no motor falso (`?tela=casca`). Dentro do app ela NÃO monta: a F8b liga isso.
// A área mostra as telas web que já existem (Configurações, Novidades), o fichário aberto pelo cartão e, para o resto, a frase de que a tela ainda não chegou à interface nova.

import { criarBarraLateral, lembrancaDoNavegador, type DestinoDaBarra } from "./barra-tela";
import type { AbaDoAtelie } from "./atelie-modelo";
import { ITENS } from "./barra-modelo";
import type { Motor, PessoaDoPerfil } from "./contrato";
import { el } from "./dom";
import { criarArmazemDoPerfil } from "./perfil-estado";
import { montarTelasDaCasca } from "./telas-casca";
import { TELAS } from "./telas/registro";

/** O que a página faz com os cliques que o app ainda não atende (Assistir): no motor falso só registra. A F8b troca por comandos da ponte. */
export interface AcoesDaCasca {
  assistir(pessoa: PessoaDoPerfil): void;
}

export const FRASE_SEM_TELA = "Esta tela ainda não chegou à interface nova. Use o app por enquanto.";

export async function montarCasca(raiz: HTMLElement, motor: Motor, versaoApp: string, acoes?: AcoesDaCasca): Promise<void> {
  const registro: AcoesDaCasca = acoes ?? {
    assistir(p) { console.info(`[casca] Assistir: ${p.apelido}`); },
  };
  const armazem = motor.perfil === undefined ? null : criarArmazemDoPerfil(motor.perfil);
  const area = el("main", "casca-conteudo");
  // uma fonte só do perfil: a barra, a categoria Perfil e o fichário leem do mesmo armazém; "Voltar" do fichário volta ao que estava à vista
  const telas = montarTelasDaCasca(area, motor, versaoApp, armazem ?? undefined, { aoVoltarDoFichario: () => { void mostrar(origem ?? "novidades"); barra.marcarAtivo(voltarPara); barra.devolverFoco(); } });
  const sem = el("div", "casca-sem-tela");
  sem.hidden = true;
  area.append(sem);

  let voltarPara: DestinoDaBarra | null = null;
  let origem: DestinoDaBarra | "novidades" | "apoiar" | null = null;
  let aoVivoAgora: DestinoDaBarra | "novidades" | "apoiar" | "fichario" | null = null;

  async function mostrar(destino: DestinoDaBarra | "novidades" | "apoiar" | "fichario", id?: string, atelie?: AbaDoAtelie): Promise<void> {
    aoVivoAgora = destino;
    if (destino === "fichario") {
      sem.hidden = true;
      await telas.abrir("fichario", id, atelie);
    } else if (TELAS.some((t) => t.nome === destino)) {
      sem.hidden = true;
      await telas.abrir(destino);
    } else {
      telas.esconder();
      const item = ITENS.find((i) => i.id === destino);
      sem.replaceChildren(el("h2", "casca-sem-titulo", item?.rotulo ?? (destino === "apoiar" ? "Apoiar o Streemu" : "")), el("p", "pagina-apoio", FRASE_SEM_TELA));
      sem.hidden = false;
    }
    await barra.atualizarPonto(); // sair das Novidades marca as vistas: o roxo da engrenagem acompanha
  }

  const barra = criarBarraLateral({
    motor, armazem, lembranca: lembrancaDoNavegador(),
    // no navegador só os itens e a engrenagem levam a uma tela de prova; o resto (Grupos, avisos, menus) fica registrado
    aoIr: (d, extra) => {
      if (d === "inicio" || d === "transmitir" || d === "assistindo" || d === "cinema" || d === "arquivos" || d === "mumu" || d === "configuracoes") { voltarPara = null; void mostrar(d); }
      else console.info(`[casca] barra: ${d}${extra?.id !== undefined ? ` ${extra.id}` : ""}`);
    },
    aoAcaoDoCartao: (acao, p) => { console.info(`[casca] ${acao}: ${p.apelido}`); },
    aoAssistir: (p) => registro.assistir(p),
    aoVerFichario: (p, atelie) => {
      if (motor.perfil === undefined || armazem === null) return;
      if (aoVivoAgora !== "fichario") { // já dentro de um fichário, o "Voltar" continua indo para onde a pessoa estava antes dele
        origem = aoVivoAgora;
        voltarPara = aoVivoAgora === "novidades" || aoVivoAgora === "apoiar" ? null : aoVivoAgora;
      }
      sem.hidden = true;
      barra.marcarAtivo(null);
      void mostrar("fichario", p.eu ? undefined : p.id, atelie);
    },
  });

  // O que as telas pedem pelo motor (o botão "Ver novidades" das Configurações): a área acompanha e a barra desmarca a engrenagem.
  motor.aoAbrirTela((nome, id, atelie) => {
    if (nome === "fichario") { barra.fecharTudo(); barra.marcarAtivo(null); void mostrar("fichario", id, atelie); return; }
    if (nome === "apoiar") { barra.fecharTudo(); barra.marcarAtivo(null); void mostrar("apoiar"); return; } // no app é o módulo apoiar (MainForm.ApoiarWeb.cs); no navegador, a frase de sempre
    if (nome === "novidades" || nome === "configuracoes" || nome === "arquivos") { barra.fecharTudo(); barra.marcarAtivo(nome === "novidades" ? null : nome); void mostrar(nome); }
  });

  raiz.replaceChildren(el("div", "casca", undefined, [barra.elemento, area]));
  void barra.iniciar();
  if (armazem !== null) void armazem.recarregar();
  await mostrar("novidades");
}

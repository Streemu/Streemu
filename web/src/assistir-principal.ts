// A página /app/assistir (plano 045, B5b): liga a sessão, a sala e o espectador ao desenho. Uma live por vez.
// Ponto de entrada próprio: não passa pelo `principal.ts` nem vai dentro do exe (o csproj só embute o pacote principal).
// A página nunca mostra nem registra código de convite, SDP ou candidato.

import "./assistir.css";
import { armazemDoNavegador } from "./armazem-web";
import { montarTelaDeAssistir, type GrupoNaTela, type LiveNaLista, type TelaDeAssistir } from "./assistir-tela";
import { codigoDeConvite, convitePendente, esquecerConvitePendente, esquecerLivePendente, guardarConviteDoEndereco, guardarLiveDoEndereco, livePendente } from "./entrada-convite";
import { criarGruposWeb } from "./grupos-web";
import { assistirWeb, type Assistir, type EstadoDeAssistir } from "./assistir-web";
import { criarParWeb, servidoresIce } from "./par-web";
import { preferenciasWeb, type PreferenciasWeb } from "./preferencias-web";
import { criarSalaWeb, urlDaSala, type EstadoDaSala, type RetratoDaSala, type SalaWeb, type SocketDaSala } from "./sala-web";
import { criarSessaoWeb, ErroDeSessao, type Buscar, type EstadoDaSessao } from "./sessao-web";

const TRAVA = "streemu-sala";
const buscar: Buscar = (url, inicio) => fetch(url, inicio);
const sessao = criarSessaoWeb(buscar);
const gruposDaConta = criarGruposWeb(buscar);
const IR_PARA_O_LOGIN = "/entrar?destino=web&volta=/app/assistir";
const armazem = armazemDoNavegador();

function agendar(acao: () => void, ms: number): () => void {
  const id = window.setTimeout(acao, ms);
  return () => window.clearTimeout(id);
}

function livesDe(retrato: RetratoDaSala, eu: string): LiveNaLista[] {
  return retrato.membros.flatMap((m) => (m.ao_vivo && m.id !== eu
    ? [{ conta: m.id, apelido: m.apelido, sala: m.ao_vivo.sala, detalhe: [m.ao_vivo.jogo, m.ao_vivo.qualidade].filter(Boolean).join(" · "), proto: m.proto }]
    : []));
}

function situacaoDe(estado: EstadoDeAssistir): string {
  if (estado.tipo === "pedindo") return "Pedindo para assistir…";
  if (estado.tipo === "conectando") return "Conectando…";
  return estado.tipo === "encerrado" ? estado.motivo : "";
}

class PaginaDeAssistir {
  private sala: SalaWeb | null = null;
  private assistindo: Assistir | null = null;
  private eu = "";
  private apelido = "";
  private preferencias: PreferenciasWeb = preferenciasWeb(armazem, "");
  private grupos: readonly GrupoNaTela[] = [];
  // a live do link "Abrir no navegador" (#live=ID): vale até achar o id em algum grupo da conta; `semAchar` são os grupos já olhados sem ela
  private procurada = "";
  private readonly semAchar = new Set<string>();

  constructor(private readonly tela: TelaDeAssistir) {}

  async comecar(): Promise<void> {
    guardarConviteDoEndereco(); // quem já estava logado e abriu o link com #convite= não passa pela tela de boas-vindas
    guardarLiveDoEndereco(); // idem para o #live=
    this.procurada = livePendente();
    this.semAchar.clear();
    this.tela.aviso("Carregando…");
    let estado: EstadoDaSessao;
    try { estado = await sessao.estado(); }
    catch (e) { return this.tela.aviso(e instanceof ErroDeSessao ? e.frase : "Algo deu errado.", this.recarregar("Tentar de novo")); }
    if (!estado.logada) return this.pedirLogin("Entre na sua conta para ver quem está transmitindo.");
    this.eu = estado.conta ?? "";
    this.preferencias = preferenciasWeb(armazem, this.eu);
    this.apelido = estado.nome ?? ""; // vazio: a sala mantém o apelido que já tem; qualquer outro texto renomearia a pessoa no grupo
    this.grupos = (estado.grupos ?? []) as unknown as GrupoNaTela[];
    this.tela.sair(() => void this.sairDaConta());
    this.mostrarConvite();
    const primeiro = this.grupos[0];
    if (!primeiro) return this.tela.aviso("Sua conta ainda não está em um grupo. Cole abaixo o convite que você recebeu.");
    this.abrirGrupo(primeiro.id);
  }

  // o convite fica à mostra sem grupo ou quando chegou um pelo link; quem já tem grupo e nenhum convite pendente não o vê
  private mostrarConvite(): void {
    const pendente = convitePendente();
    const visivel = this.grupos.length === 0 || pendente !== "";
    this.tela.convite(visivel ? { preenchido: pendente, aoEnviar: (texto) => void this.entrarComConvite(texto) } : null);
  }

  private async entrarComConvite(texto: string): Promise<void> {
    const codigo = codigoDeConvite(texto);
    if (!codigo) return this.tela.aviso("Esse convite não parece certo. Cole o código de 16 letras ou o link inteiro que você recebeu.");
    this.tela.aviso("Entrando no grupo…");
    try { await gruposDaConta.entrar(codigo, this.apelido); }
    catch (e) { return this.tela.aviso(e instanceof ErroDeSessao ? e.frase : "Algo deu errado.", this.recarregar("Tentar de novo")); }
    esquecerConvitePendente();
    await this.comecar();
  }

  // apaga o cookie no Worker e volta para a tela de boas-vindas (sem cookie, /app mostra a entrada)
  private async sairDaConta(): Promise<void> {
    this.fechar();
    try { await sessao.sair(); }
    catch (e) { return this.tela.aviso(e instanceof ErroDeSessao ? e.frase : "Não consegui sair. Tente de novo.", this.recarregar("Tentar de novo")); }
    location.assign("/app");
  }

  private recarregar(rotulo: string) {
    return { rotulo, aoClicar: () => location.reload() };
  }

  private pedirLogin(texto: string): void {
    this.tela.aviso(texto, { rotulo: "Entrar", aoClicar: () => location.assign(IR_PARA_O_LOGIN) });
  }

  private abrirGrupo(id: string): void {
    this.fechar();
    this.tela.lives(null, () => {});
    this.tela.grupos(this.grupos, id, (outro) => { if (outro !== id) this.abrirGrupo(outro); });
    this.tela.aviso("Entrando na sala…");
    this.sala = criarSalaWeb({
      apelido: this.apelido,
      abrirSocket: () => new WebSocket(urlDaSala(location.origin, id)) as unknown as SocketDaSala,
      agendar,
      ouvintes: {
        aoMudarEstado: (e) => this.salaMudou(e),
        aoReceberMembros: (r) => { this.assistindo?.membros(r); this.tela.lives(livesDe(r, this.eu), (l) => this.assistir(l)); this.procurarLive(id, r); },
        aoReceberDe: (de, _apelido, msg, cx) => this.assistindo?.receberDe(de, msg, cx),
        aoNaoEntregar: (para, cx) => this.assistindo?.naoEntregue(para, cx),
        aoEncerrarLive: (conta) => this.assistindo?.liveEncerrada(conta),
      },
    });
  }

  // Acha a live do link entre os grupos da conta, um de cada vez (a página tem uma sala só). Não começa a tocar: o som só toca depois de um clique, então a pessoa clica em Assistir.
  private procurarLive(grupo: string, retrato: RetratoDaSala): void {
    if (!this.procurada) return;
    const live = livesDe(retrato, this.eu).find((l) => l.sala === this.procurada);
    if (live) return this.acharLive(live);
    this.semAchar.add(grupo);
    const proximo = this.grupos.find((g) => !this.semAchar.has(g.id));
    if (proximo) return this.abrirGrupo(proximo.id);
    this.procurada = "";
    esquecerLivePendente();
    this.tela.aviso("Essa transmissão já acabou ou não é de nenhum dos seus grupos.");
  }

  private acharLive(live: LiveNaLista): void {
    this.procurada = "";
    esquecerLivePendente();
    this.tela.aviso(`${live.apelido} está ao vivo. Clique em Assistir para ver.`);
  }

  private salaMudou(estado: EstadoDaSala): void {
    if (estado.tipo === "parada") return;
    if (estado.tipo === "conectada") return this.tela.aviso("");
    if (estado.tipo === "reconectando") {
      this.tela.aviso("Sem conexão com a sala. Reconectando…");
      if (!estado.abriu) void this.conferirSessao();
      return;
    }
    this.salaAcabou(estado.tipo);
  }

  private salaAcabou(motivo: "outra_aba" | "removido" | "sessao" | "saiu"): void {
    this.fechar();
    this.tela.lives(null, () => {});
    if (motivo === "sessao") {
      this.tela.grupos([], "", () => {}); // sem sessão não há grupo para escolher
      return this.pedirLogin("Sua sessão acabou. Entre de novo.");
    }
    if (motivo === "outra_aba") return this.tela.aviso("O Streemu está aberto em outra aba.", this.recarregar("Usar aqui"));
    this.tela.aviso(motivo === "removido" ? "Você não faz mais parte deste grupo." : "Você saiu deste grupo.", this.recarregar("Atualizar"));
  }

  // a conexão que nem abre não diz o motivo: pode ser a sessão que venceu
  private async conferirSessao(): Promise<void> {
    const estado = await sessao.estado().catch(() => null);
    if (estado && !estado.logada) this.salaAcabou("sessao");
  }

  private assistir(live: LiveNaLista): void {
    const sala = this.sala;
    if (!sala) return;
    this.assistindo?.parar();
    this.assistindo = assistirWeb({
      alvo: live,
      sessao: crypto.randomUUID(),
      sala,
      agendar,
      abrirPar: async (eventos) => criarParWeb(await servidoresIce(buscar), eventos),
      aoMudar: (estado) => this.mostrar(live, estado),
    });
  }

  private mostrar(live: LiveNaLista, estado: EstadoDeAssistir): void {
    if (estado.tipo === "parado") return this.tela.palco(null);
    const rotulo = estado.tipo === "encerrado" ? "Fechar" : "Parar";
    this.tela.palco({
      titulo: live.apelido,
      situacao: situacaoDe(estado),
      midia: estado.tipo === "assistindo" ? estado.midia : null,
      som: { ...this.preferencias.som(live.conta), aoMudar: (mudanca) => this.preferencias.guardarSom(live.conta, mudanca) },
      botao: { rotulo, aoClicar: () => { this.assistindo?.parar(); this.tela.palco(null); } },
    });
  }

  fechar(): void {
    this.assistindo?.parar();
    this.assistindo = null;
    this.tela.palco(null);
    this.sala?.parar();
    this.sala = null;
  }
}

// Contrato 5.7: uma conexão com a sala por navegador, senão duas abas se derrubam. A outra aba espera a vez.
function naVez(tela: TelaDeAssistir, comecar: () => void): void {
  if (!navigator.locks) return comecar();
  const segurar = (): Promise<void> => { comecar(); return new Promise<void>(() => {}); };
  void navigator.locks.request(TRAVA, { ifAvailable: true }, (trava) => {
    if (trava) return segurar();
    tela.aviso("O Streemu está aberto em outra aba. Feche a outra para assistir aqui.");
    void navigator.locks.request(TRAVA, segurar);
    return undefined;
  });
}

document.documentElement.dataset["tema"] = "auto";
const tela = montarTelaDeAssistir(document.getElementById("assistir")!);
const pagina = new PaginaDeAssistir(tela);
window.addEventListener("pagehide", () => pagina.fechar());
window.addEventListener("pageshow", (e) => { if (e.persisted) location.reload(); });
naVez(tela, () => void pagina.comecar());

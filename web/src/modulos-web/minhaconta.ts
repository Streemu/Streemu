// O módulo `minhaconta` no navegador: nome, foto (spec 058) e sair, só pelo que o site tem de rota. O estado é o mesmo que o app manda (perfil-conta-modelo.ts), para a mesma tela.
// Não há Discord, vincular nem excluir aqui, e o navegador NUNCA envia foto sozinho (o `X-Streemu-Foto-Inicial` é só do app).

import { prepararFoto, type AbrirImagem } from "../foto-web";
import type { EstadoDaMinhaConta } from "../perfil-conta-modelo";
import { chamarWeb, ErroDeSessao, type Buscar } from "../sessao-web";
import type { CanalWeb, ModuloWeb } from "./canal";
import type { ContaESalas } from "./conta-e-salas";
import { urlDaFoto, visualSeguro } from "./visual";

export const NOME_MAXIMO = 24; // NOME_MAX de relay/contas.js
export const FRASE_ENVIANDO = "Enviando a foto...";
export const FRASE_REMOVENDO = "Removendo a foto...";
export const FRASE_OCUPADO = "Espere a foto anterior terminar.";
export const FRASE_SEM_REDE = "Não consegui falar com o servidor. Confira a conexão e tente de novo.";

export interface DependenciasDaMinhaConta {
  readonly buscar: Buscar;
  readonly salas: ContaESalas;
  readonly canal: Pick<CanalWeb, "emitir">;
  readonly abrirImagem: AbrirImagem;
  /** A escolha de arquivo; `null` se a pessoa desistir. */
  readonly escolherArquivo: () => Promise<Blob | null>;
  readonly navegar: (url: string) => void;
}

interface Lida { readonly nome: string; readonly foto: string | null; readonly semFoto: boolean }

export function criarMinhaContaWeb(deps: DependenciasDaMinhaConta): ModuloWeb {
  const { salas, buscar, canal } = deps;
  let geracao = 0, dono = "";
  let lida: Lida | null = null;
  let situacao: { texto: string; tentar: boolean } | null = null;
  let repetir: (() => Promise<void>) | null = null;
  let vistaNaSala: string | null = null;
  let mudancas = 0; // sobe quando a foto muda (sala ou envio): a leitura que estava a caminho é refeita
  let ocupada: object | null = null; // uma operação da foto por vez: duas juntas terminavam com a foto errada

  const conta = (): string => (salas.situacao.tipo === "logada" ? salas.situacao.conta : "");

  /** A conta entrou, saiu ou trocou: nada de uma vale para a outra. */
  function conferirDono(): void {
    if (conta() === dono) return;
    dono = conta();
    geracao += 1;
    lida = null; situacao = null; repetir = null; vistaNaSala = null; ocupada = null;
  }

  function estado(): EstadoDaMinhaConta {
    conferirDono();
    const logada = salas.situacao.tipo === "logada" ? salas.situacao : null;
    return {
      navegador: true, ocupada: ocupada !== null, semFoto: lida?.semFoto === true, temConta: logada !== null, geracao, nome: lida?.nome ?? logada?.nome ?? "", nomeMaximo: NOME_MAXIMO,
      avatar: urlDaFoto(lida?.foto, "g"), temAvatar: (lida?.foto ?? null) !== null, foto: situacao,
      usarDiscord: false, participarDiscord: false, situacao: logada !== null ? "Você está conectado neste navegador." : "", podeVincular: false, espera: null, aviso: null, temEndereco: false,
      textos: { sairDestePc: "Sai só deste navegador. Seus grupos continuam na conta.", vincular: "", sairDeTodos: "Encerra a sessão em todos os navegadores e aparelhos.", excluir: "" },
    };
  }

  const emitir = (): void => canal.emitir("minhaconta", estado());

  async function ler(): Promise<void> {
    conferirDono();
    const eu = dono;
    let antes: number, r: { nome?: unknown; foto?: unknown };
    do {
      antes = mudancas;
      r = (await chamarWeb(buscar, "GET", "/web/api/conta")) as { nome?: unknown; foto?: unknown };
      if (eu !== conta()) return;
    } while (antes !== mudancas);
    // sem o campo `foto` o servidor não guarda fotos (sem o bucket): a tela esconde os botões
    lida = { nome: typeof r.nome === "string" ? r.nome : "", foto: typeof r.foto === "string" ? r.foto : null, semFoto: !("foto" in r) };
  }

  // a foto trocada em outro aparelho chega pela sala: quem manda é o servidor, então lê de novo
  salas.aoMudar(() => {
    const trocou = conta() !== dono;
    conferirDono();
    if (dono === "") { if (trocou) emitir(); return; }
    const visto = salas.visDe(dono);
    if (visto === undefined) return;
    const agora = visualSeguro(visto.vis).foto ?? "";
    const antes = vistaNaSala;
    if (agora === antes) return;
    vistaNaSala = agora;
    mudancas += 1;
    // a leitura que falhou não conta como vista: o próximo aviso da sala tenta de novo
    if (lida !== null && agora !== (urlDaFoto(lida.foto) ?? "")) void ler().then(emitir, () => { if (vistaNaSala === agora) vistaNaSala = antes; });
  });

  /** Um envio ou remoção com o "enviando", o erro com a frase do servidor e o "Tentar de novo" quando repetir pode resolver. */
  async function mandar(fazer: () => Promise<string | null>, andamento: string): Promise<void> {
    const eu = dono;
    repetir = null;
    situacao = { texto: andamento, tentar: false };
    emitir();
    try {
      const foto = await fazer();
      if (eu !== conta()) return;
      mudancas += 1;
      if (lida !== null) lida = { ...lida, foto };
      else await ler();
      situacao = null;
    } catch (e) {
      if (eu !== conta()) return;
      const status = e instanceof ErroDeSessao ? e.status : 0;
      // recusa do servidor (400, 403, 413...) não muda repetindo; rede e 5xx, sim
      const tentar = status === 0 || status >= 500;
      situacao = { texto: e instanceof ErroDeSessao ? e.frase : FRASE_SEM_REDE, tentar };
      if (tentar) repetir = () => mandar(fazer, andamento);
      if (status === 401) await salas.conferir();
    }
    emitir();
  }

  async function enviar(grande: Blob, mini: Blob): Promise<string | null> {
    const corpo = new FormData();
    corpo.append("grande", grande, "g");
    corpo.append("mini", mini, "m");
    let r: Response;
    try { r = await buscar("/web/api/conta/foto", { method: "POST", headers: { "x-streemu-web": "1" }, credentials: "same-origin", body: corpo }); }
    catch { throw new ErroDeSessao("servidor_indisponivel", FRASE_SEM_REDE, 0); }
    const json = (await r.json().catch(() => ({}))) as { foto?: unknown; erro?: string; texto?: string };
    if (!r.ok) throw new ErroDeSessao(json.erro ?? "erro_desconhecido", json.texto ?? FRASE_SEM_REDE, r.status);
    return typeof json.foto === "string" ? json.foto : null;
  }

  const ocupado = () => ({ aviso: FRASE_OCUPADO, erro: true });

  /** Roda a operação da foto se não houver outra; a tela desabilita os botões enquanto `ocupada`. */
  async function sozinha<T>(fazer: () => Promise<T>): Promise<T | ReturnType<typeof ocupado>> {
    if (ocupada !== null) return ocupado();
    const vez = {};
    ocupada = vez;
    emitir();
    try { return await fazer(); }
    finally { if (ocupada === vez) { ocupada = null; emitir(); } }
  }

  return {
    async obter() {
      await salas.carregar();
      conferirDono();
      if (dono !== "") await ler();
      return estado();
    },
    acoes: {
      async salvarNome(dados) {
        const nome = String(dados["nome"] ?? "").trim();
        try {
          const r = (await chamarWeb(buscar, "POST", "/web/api/conta/nome", { nome })) as { nome?: unknown };
          if (lida !== null) lida = { ...lida, nome: typeof r.nome === "string" ? r.nome : nome };
          await salas.recarregar().catch(() => {}); // o nome já foi salvo: as salas se acertam depois
          emitir();
          return { ok: true, texto: "Nome salvo." };
        } catch (e) {
          if (!(e instanceof ErroDeSessao)) throw e;
          return { ok: false, texto: e.frase };
        }
      },
      async escolherAvatar() {
        conferirDono();
        const eu = dono; // a foto escolhida é desta conta: se ela mudar no caminho, desiste
        if (ocupada !== null) return ocupado();
        if (eu === "") return {};
        const arquivo = await deps.escolherArquivo(); // antes de qualquer outra espera: o navegador só abre a escolha dentro do clique
        if (arquivo === null || conta() !== eu) return {};
        return sozinha(async () => {
          const foto = await prepararFoto(arquivo, deps.abrirImagem);
          if (conta() !== eu) return {};
          if ("erro" in foto) return { aviso: foto.erro, erro: true };
          await mandar(() => enviar(foto.grande, foto.mini), FRASE_ENVIANDO);
          return foto.aviso !== null && situacao === null ? { aviso: foto.aviso } : {};
        });
      },
      removerAvatar: () => sozinha(() => mandar(async () => { await chamarWeb(buscar, "POST", "/web/api/conta/foto/remover", {}); return null; }, FRASE_REMOVENDO)),
      tentarFoto: () => { const de = repetir; return de === null ? undefined : sozinha(de); },
      sairDestePc: () => salas.sair(),
      async sairDeTodos() {
        // o servidor exige login recente: devolve a página que termina o fluxo
        const r = (await chamarWeb(buscar, "POST", "/web/sair-de-todos", {})) as { url?: unknown };
        if (typeof r.url === "string" && r.url.startsWith("/entrar?")) deps.navegar(r.url);
      },
    },
  };
}

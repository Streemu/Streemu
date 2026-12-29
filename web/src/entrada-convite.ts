// O convite que chega no endereço da página do navegador (/app#convite=CODIGO). Fica no fragmento porque o fragmento nunca vai ao servidor, ao log nem ao Referer;
// a página guarda o código só nesta aba (sessionStorage) até o login terminar; a casca (ou a página de assistir) o usa e apaga.

const ALFABETO_DO_CONVITE = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
export const CHAVE_DO_CONVITE_PENDENTE = "streemu.convite.pendente";

/** Código de 16 letras do alfabeto do relay, ou "" se o texto não é um convite. Aceita o código solto (com hífens) ou o link `.../g/CODIGO`. Ex.: codigoDeConvite("abcd-efgh-jkmn-pqrs"). */
export function codigoDeConvite(texto: string): string {
  const depoisDoG = texto.includes("/g/") ? texto.slice(texto.indexOf("/g/") + 3).split(/[?#]/)[0] ?? "" : texto;
  let bruto = "";
  try { bruto = decodeURIComponent(depoisDoG); } catch { return ""; }
  const codigo = bruto.replace(/[-\s]/g, "").toUpperCase();
  const valido = codigo.length === 16 && [...codigo].every((c) => ALFABETO_DO_CONVITE.includes(c));
  return valido ? codigo : "";
}

/** O convite do fragmento do endereço, ou "" se o fragmento não é `#convite=CODIGO` válido. Ex.: conviteDoFragmento("#convite=abcd-efgh-jkmn-pqrs"). */
export function conviteDoFragmento(fragmento: string): string {
  const achado = /^#convite=([^&]*)$/.exec(fragmento);
  return achado ? codigoDeConvite(achado[1] ?? "") : "";
}

/** O convite guardado nesta aba, ou "". */
export function convitePendente(): string {
  try { return codigoDeConvite(sessionStorage.getItem(CHAVE_DO_CONVITE_PENDENTE) ?? ""); } catch { return ""; }
}

export function esquecerConvitePendente(): void {
  try { sessionStorage.removeItem(CHAVE_DO_CONVITE_PENDENTE); } catch { /* sem armazenamento: nada a apagar */ }
}

/** Guarda o convite do endereço nesta aba e tira o fragmento da barra. Serve à /app e à página de assistir. */
export function guardarConviteDoEndereco(): void {
  const codigo = conviteDoFragmento(location.hash);
  if (!codigo) return;
  try { sessionStorage.setItem(CHAVE_DO_CONVITE_PENDENTE, codigo); } catch { /* aba sem armazenamento: a pessoa cola o convite depois */ }
  history.replaceState(null, "", location.pathname + location.search);
}

// O código do link da live (spec 059). Só a página /l/<código> do site o guarda, no clique em "Assistir no navegador"; a interface web só o lê e apaga. Ele NUNCA é
// aceito pelo endereço: um link pronto para a /app com o código poria a pessoa num grupo sem o aceite que a página /l/ mostra.
export const CHAVE_DO_LINK_DA_LIVE = "streemu.linklive.pendente"; // a mesma de site/public/link.js, que grava `CODIGO:hora do clique em ms`
/** Passado isto o clique já não vale como aceite: ninguém deve entrar num grupo por uma aba esquecida no login. */
export const VALIDADE_DO_LINK_DA_LIVE_MS = 30 * 60_000;
const FORMATO_DO_LINK_DA_LIVE = /^([ABCDEFGHJKMNPQRSTUVWXYZ23456789]{20}):(\d{1,15})$/;

/** O código guardado há pouco nesta aba pelo clique na página do link, ou "". Velho, sem hora ou fora do formato é descartado. */
export function linkDaLivePendente(): string {
  try {
    const guardado = sessionStorage.getItem(CHAVE_DO_LINK_DA_LIVE);
    if (guardado === null) return "";
    const [, codigo = "", hora = ""] = FORMATO_DO_LINK_DA_LIVE.exec(guardado) ?? [];
    const idade = Date.now() - Number(hora);
    if (codigo && idade >= -60_000 && idade <= VALIDADE_DO_LINK_DA_LIVE_MS) return codigo;
    esquecerLinkDaLive();
    return "";
  } catch { return ""; }
}

export function esquecerLinkDaLive(): void {
  try { sessionStorage.removeItem(CHAVE_DO_LINK_DA_LIVE); } catch { /* sem armazenamento: nada a apagar */ }
}

// A live que o link "Abrir no navegador" do Discord quer abrir (/app/assistir#live=ID): mesmo caminho do convite (fragmento, sessionStorage na aba, barra limpa).
// O id é o mesmo que o relay aceita em /assistir/<id>.
export const CHAVE_DA_LIVE_PENDENTE = "streemu.live.pendente";
const FORMATO_DO_ID_DE_LIVE = /^[A-Za-z0-9]{6,40}$/;

/** O id de live do fragmento, ou "" se não é `#live=ID` válido. Ex.: liveDoFragmento("#live=abc123XYZ"). */
export function liveDoFragmento(fragmento: string): string {
  const achado = /^#live=([^&]*)$/.exec(fragmento);
  const id = achado?.[1] ?? "";
  return FORMATO_DO_ID_DE_LIVE.test(id) ? id : "";
}

/** A live guardada nesta aba pelo endereço, ou "". */
export function livePendente(): string {
  try { return liveDoFragmento("#live=" + (sessionStorage.getItem(CHAVE_DA_LIVE_PENDENTE) ?? "")); } catch { return ""; }
}

export function esquecerLivePendente(): void {
  try { sessionStorage.removeItem(CHAVE_DA_LIVE_PENDENTE); } catch { /* sem armazenamento: nada a apagar */ }
}

/** Guarda a live do endereço nesta aba e tira o fragmento da barra. Serve à /app e à página de assistir. */
export function guardarLiveDoEndereco(): void {
  const id = liveDoFragmento(location.hash);
  if (!id) return;
  try { sessionStorage.setItem(CHAVE_DA_LIVE_PENDENTE, id); } catch { /* aba sem armazenamento: a pessoa clica em Assistir na lista */ }
  history.replaceState(null, "", location.pathname + location.search);
}

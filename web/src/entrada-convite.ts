// O convite que chega no endereço da tela de boas-vindas (/app#convite=CODIGO). Fica no fragmento porque o fragmento nunca vai ao servidor, ao log nem ao Referer;
// a tela guarda o código só nesta aba (sessionStorage) até o login terminar, e a página de assistir (L3) o usa e apaga.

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

/** O convite guardado pela tela de boas-vindas nesta aba, ou "". */
export function convitePendente(): string {
  try { return codigoDeConvite(sessionStorage.getItem(CHAVE_DO_CONVITE_PENDENTE) ?? ""); } catch { return ""; }
}

export function esquecerConvitePendente(): void {
  try { sessionStorage.removeItem(CHAVE_DO_CONVITE_PENDENTE); } catch { /* sem armazenamento: nada a apagar */ }
}

/** Guarda o convite do endereço nesta aba e tira o fragmento da barra. Serve à tela de boas-vindas e à página de assistir (quem já está logado e abre o link). */
export function guardarConviteDoEndereco(): void {
  const codigo = conviteDoFragmento(location.hash);
  if (!codigo) return;
  try { sessionStorage.setItem(CHAVE_DO_CONVITE_PENDENTE, codigo); } catch { /* aba sem armazenamento: a pessoa cola o convite depois */ }
  history.replaceState(null, "", location.pathname + location.search);
}

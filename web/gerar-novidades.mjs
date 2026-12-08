// Converte app/Streemu/NOVIDADES.md em src/novidades.gerado.json, com as mesmas regras de Util/Novidades.cs
// (cabeçalho "## X.Y.Z — AAAA-MM-DD", "## Não lançado", "### grupo", "- **Título:** detalhe", "!obrigatoria").
// Só para a prova T7; em produção o texto é publicado junto com o site (CONTRATO-INTERFACE 3.5).
import { createHash } from "node:crypto";
import { readFileSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const ORIGEM = fileURLToPath(new URL("../app/Streemu/NOVIDADES.md", import.meta.url));
const DESTINO = fileURLToPath(new URL("./src/novidades.gerado.json", import.meta.url));
const GRUPOS = { novo: "Novo", melhorias: "Melhorias", "correções": "Correções", correcoes: "Correções" };

// Mesma normalização de Novidades.Chave (Util/Novidades.cs:186): espaços repetidos viram um, sem ":" no fim.
const chaveDe = (titulo) => createHash("sha1").update(titulo.trim().toLowerCase().replace(/\s+/g, " ").replace(/:+$/, "").trim()).digest("hex").slice(0, 12);

function cabecalho(linha) {
  const texto = linha.slice(3).trim();
  const obrigatoria = /!obrigat[oó]ria/i.test(texto);
  const limpo = texto.replace(/!obrigat[oó]ria/i, "").trim();
  if (/^n[aã]o lan[cç]ado$/i.test(limpo)) return { rotulo: "Não lançado", data: null, resumo: "", obrigatoria, itens: [] };
  const m = /^(\d+\.\d+\.\d+)(?:\s+[—-]\s+(\d{4}-\d{2}-\d{2}))?$/.exec(limpo);
  return m ? { rotulo: m[1], data: m[2] ?? null, resumo: "", obrigatoria, itens: [] } : null;
}

function item(linha, grupo) {
  const m = /^[-*]\s+\*\*(.+?)\*\*\s*:?\s*(.*)$/.exec(linha);
  if (!m) return null;
  const titulo = m[1].replace(/:$/, "").trim();
  return { grupo, titulo, detalhe: m[2].trim(), chave: chaveDe(titulo) };
}

function converter(texto) {
  const versoes = [];
  let atual = null;
  let grupo = "";
  for (const linha of texto.replace(/<!--[\s\S]*?-->/g, "").split(/\r?\n/)) {
    if (linha.startsWith("## ")) { atual = cabecalho(linha); grupo = ""; if (atual) versoes.push(atual); continue; }
    if (!atual) continue;
    if (linha.startsWith("### ")) { const n = linha.slice(4).trim(); grupo = GRUPOS[n.toLowerCase()] ?? n; continue; }
    const novo = item(linha, grupo);
    if (novo) atual.itens.push(novo);
    else if (/^\s+\S/.test(linha) && atual.itens.length) atual.itens.at(-1).detalhe += " " + linha.trim();
    else if (linha.trim() && !grupo && !linha.startsWith("#")) atual.resumo = linha.trim();
  }
  return versoes.filter((v) => v.itens.length > 0);
}

writeFileSync(DESTINO, JSON.stringify(converter(readFileSync(ORIGEM, "utf8"))));
console.log("gerado", DESTINO);
